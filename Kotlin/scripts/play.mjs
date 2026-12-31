#!/usr/bin/env node
/**
 * Puts the phone app and the Wear OS app on Google Play.
 *
 *   node scripts/play.mjs key                    make the upload key (once)
 *   node scripts/play.mjs check                  what's ready and what isn't
 *   node scripts/play.mjs upload                 build, sign, and add to internal testing as a draft
 *   node scripts/play.mjs upload --release       the same, and testers get it now
 *
 *   --track <name>     internal (the default), beta, production, or a closed track's name
 *   --only phone|wear  one app
 *   --notes "..."      what's new, in English
 *   --dry-run          Google checks everything, and nothing is kept
 *   --project <dir>    another folder with the same app/ and wear/ modules
 *
 * Once, by hand, in Play Console: make the app and upload its first bundle.
 * For the watch, turn on Wear OS in Test and release > Advanced settings >
 * Form factors. Google has no other way to do either. README.md has the steps.
 */
import { spawnSync } from "node:child_process";
import { createSign, randomBytes } from "node:crypto";
import { existsSync, readFileSync, realpathSync, writeFileSync } from "node:fs";
import { homedir } from "node:os";
import { dirname, isAbsolute, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { parseArgs } from "node:util";

const API = "https://androidpublisher.googleapis.com";
const TOKEN = "https://oauth2.googleapis.com/token";
const SCOPE = "https://www.googleapis.com/auth/androidpublisher";
const KEY_FILE = "play-service-account.json";
const SIGNING_FILE = "keystore.properties";

/** Something the person can fix. Shown without a stack trace. */
export class PlayError extends Error {}

const APPS = {
	phone: { module: "app", label: "The phone app" },
	wear: { module: "wear", label: "The watch app" },
};

// ── The project ────────────────────────────────────────────────────────────

/** The apps in a project, as their Gradle files describe them. */
export function readApps(root) {
	const apps = [];
	for (const [kind, { module, label }] of Object.entries(APPS)) {
		const file = join(root, module, "build.gradle.kts");
		if (!existsSync(file)) continue;
		const text = readFileSync(file, "utf8");
		const id = /^\s*applicationId\s*=\s*"([^"]+)"/m.exec(text)?.[1];
		const code = /^\s*versionCode\s*=\s*([\d_]+)/m.exec(text)?.[1];
		const version = /^\s*versionName\s*=\s*"([^"]+)"/m.exec(text)?.[1];
		if (!id || !code || !version) {
			throw new PlayError(`${module}/build.gradle.kts needs an applicationId, a versionCode and a versionName.`);
		}
		apps.push({
			kind,
			module,
			label,
			id,
			version,
			code: Number(code.replaceAll("_", "")),
			bundle: join(root, module, `build/outputs/bundle/release/${module}-release.aab`),
		});
	}
	if (apps.length === 0) throw new PlayError(`There's no app/ or wear/ in ${root}.`);
	const [first, second] = apps;
	if (second && first.id !== second.id) {
		throw new PlayError(`The phone app is ${first.id} and the watch app is ${second.id}. Play needs one id for both.`);
	}
	if (second && first.code === second.code) {
		throw new PlayError(`Both apps have versionCode ${first.code}. Play takes each number once, so give the watch its own.`);
	}
	return apps;
}

/** Google's name for a track. Internal testing is "qa" there, and the watch has tracks of its own. */
export function trackName(name, kind) {
	const track = name === "internal" ? "qa" : name;
	return kind === "wear" ? `wear:${track}` : track;
}

/**
 * The track with this release on it. Play replaces the whole list, so a draft
 * is sent beside what people already have, never instead of it.
 */
export function withRelease(track, existing, app, { release = false, notes } = {}) {
	const next = {
		name: app.version,
		versionCodes: [String(app.code)],
		status: release ? "completed" : "draft",
		...(notes ? { releaseNotes: [{ language: "en-US", text: notes }] } : {}),
	};
	const kept = release ? [] : (existing ?? []).filter((one) => one.status !== "draft");
	return { track, releases: [...kept, next] };
}

/** The service account's key, from GOOGLE_PLAY_SERVICE_ACCOUNT (its text or a path) or the project. */
export function readAccount(root, env = process.env) {
	const given = env.GOOGLE_PLAY_SERVICE_ACCOUNT?.trim();
	let text = given?.startsWith("{") ? given : undefined;
	if (!text) {
		const path = given ? resolve(given.replace(/^~(?=\/)/, homedir())) : join(root, KEY_FILE);
		if (!existsSync(path)) {
			throw new PlayError(
				given
					? `GOOGLE_PLAY_SERVICE_ACCOUNT points at ${path}, and there's no file there.`
					: `There's no Google key. Save your service account's JSON key as ${KEY_FILE}, or set GOOGLE_PLAY_SERVICE_ACCOUNT.`,
			);
		}
		text = readFileSync(path, "utf8");
	}
	let account;
	try {
		account = JSON.parse(text);
	} catch {
		throw new PlayError("The Google key isn't the JSON file Google gave you.");
	}
	if (account.type !== "service_account" || !account.client_email || !account.private_key) {
		throw new PlayError("That Google key isn't a service account's. Make one in Google Cloud > IAM > Service accounts > Keys.");
	}
	return account;
}

function readSigning(root) {
	const file = join(root, SIGNING_FILE);
	if (!existsSync(file)) return null;
	const values = Object.fromEntries(
		readFileSync(file, "utf8")
			.split("\n")
			.filter((line) => line.includes("=") && !line.startsWith("#"))
			.map((line) => [line.slice(0, line.indexOf("=")).trim(), line.slice(line.indexOf("=") + 1).trim()]),
	);
	const store = values.storeFile && (isAbsolute(values.storeFile) ? values.storeFile : join(root, values.storeFile));
	return store && existsSync(store) ? store : null;
}

// ── Google ─────────────────────────────────────────────────────────────────

const encode = (value) => Buffer.from(JSON.stringify(value)).toString("base64url");

/** Google's own reason, with what to do about the ones people meet. */
function explain(status, body, kind) {
	let said = body;
	try {
		said = JSON.parse(body).error?.message ?? body;
	} catch {}
	const words = String(said || `Google answered ${status}.`).trim();
	if (/draft app/i.test(words)) return `${words}\nThis app hasn't been published yet, so Play only takes drafts. Leave out --release.`;
	if (/already been used/i.test(words)) return `${words}\nRaise versionCode in ${APPS[kind]?.module ?? "app"}/build.gradle.kts.`;
	if (/package not found/i.test(words)) {
		return `${words}\nMake the app in Play Console and upload its first bundle there. Google's API can't start one.`;
	}
	if (status === 403 || status === 401) {
		return `${words}\nIn Play Console > Users and permissions, invite the service account's email and let it release this app.`;
	}
	if (kind === "wear" && (status === 404 || /track/i.test(words))) {
		return `${words}\nTurn on Wear OS in Play Console > Test and release > Advanced settings > Form factors.`;
	}
	return words;
}

async function signIn(account, fetch) {
	const now = Math.floor(Date.now() / 1000);
	const claim = `${encode({ alg: "RS256", typ: "JWT" })}.${encode({
		iss: account.client_email,
		scope: SCOPE,
		aud: TOKEN,
		iat: now,
		exp: now + 3600,
	})}`;
	let signature;
	try {
		signature = createSign("RSA-SHA256").update(claim).sign(account.private_key, "base64url");
	} catch {
		throw new PlayError("The Google key's private key can't be read. Download a new one.");
	}
	const answer = await fetch(TOKEN, {
		method: "POST",
		headers: { "content-type": "application/x-www-form-urlencoded" },
		body: new URLSearchParams({
			grant_type: "urn:ietf:params:oauth:grant-type:jwt-bearer",
			assertion: `${claim}.${signature}`,
		}).toString(),
		signal: AbortSignal.timeout(30_000),
	});
	const body = await answer.json().catch(() => ({}));
	if (!answer.ok || !body.access_token) {
		throw new PlayError(`Google didn't accept the key: ${body.error_description ?? body.error ?? answer.status}.`);
	}
	return body.access_token;
}

/** One change to the app's listing. Nothing in it is kept unless [work] says so. */
async function withEdit({ account, id, fetch }, work) {
	const token = await signIn(account, fetch);
	const base = `/androidpublisher/v3/applications/${encodeURIComponent(id)}/edits`;
	const call = async (method, path, { json, bytes, kind } = {}) => {
		const answer = await fetch(`${API}${bytes ? "/upload" : ""}${base}${path}`, {
			method,
			headers: {
				authorization: `Bearer ${token}`,
				...(bytes ? { "content-type": "application/octet-stream" } : {}),
				...(json ? { "content-type": "application/json" } : {}),
			},
			body: bytes ?? (json ? JSON.stringify(json) : undefined),
			// Google reads a whole bundle before it answers.
			signal: AbortSignal.timeout(bytes ? 600_000 : 60_000),
		});
		const text = await answer.text();
		if (!answer.ok) throw new PlayError(explain(answer.status, text, kind));
		return text ? JSON.parse(text) : {};
	};
	const { id: edit } = await call("POST", "");
	const inEdit = (method, path, options) => call(method, `/${edit}${path}`, options);
	let isKept = false;
	try {
		const result = await work(inEdit);
		isKept = result === "kept";
	} finally {
		// Left open, it would expire on its own. A failure here changes nothing.
		if (!isKept) await inEdit("DELETE", "").catch(() => {});
	}
}

/** Uploads bundles that are already built. */
export async function publish({ apps, account, track = "internal", release = false, notes, dryRun = false, fetch = globalThis.fetch, log = console.log }) {
	await withEdit({ account, id: apps[0].id, fetch }, async (call) => {
		const { bundles = [] } = await call("GET", "/bundles");
		const used = new Set(bundles.map((bundle) => Number(bundle.versionCode)));
		// Before any upload, so two apps never go up as one.
		for (const app of apps) {
			if (used.has(app.code)) {
				throw new PlayError(`Play already has ${app.module} ${app.code}. Raise versionCode in ${app.module}/build.gradle.kts.`);
			}
		}
		for (const app of apps) {
			log(`Uploading ${app.module} ${app.version} (${app.code})…`);
			const sent = await call("POST", "/bundles?uploadType=media", { bytes: readFileSync(app.bundle), kind: app.kind });
			if (Number(sent.versionCode) !== app.code) {
				throw new PlayError(`The ${app.module} bundle says ${sent.versionCode}, not ${app.code}. Build it again.`);
			}
			const name = trackName(track, app.kind);
			const path = `/tracks/${encodeURIComponent(name)}`;
			const now = await call("GET", path, { kind: app.kind });
			await call("PUT", path, { json: withRelease(name, now.releases, app, { release, notes }), kind: app.kind });
		}
		await call("POST", ":validate");
		if (dryRun) {
			log("Google accepts it. Nothing was kept, because this was a dry run.");
			return;
		}
		await call("POST", ":commit");
		log(release ? "Done. Google sends it out once it has looked it over." : "Done. It's a draft: open it in Play Console to send it out.");
		return "kept";
	});
}

// ── Commands ───────────────────────────────────────────────────────────────

function makeKey(root, id) {
	const store = join(root, "upload-key.jks");
	for (const file of [store, join(root, SIGNING_FILE)]) {
		if (existsSync(file)) throw new PlayError(`${file} is already there, and it isn't replaced: Play knows this app by that key.`);
	}
	const password = randomBytes(24).toString("base64url");
	const made = spawnSync(
		process.env.JAVA_HOME ? join(process.env.JAVA_HOME, "bin/keytool") : "keytool",
		["-genkeypair", "-keystore", store, "-alias", "upload", "-keyalg", "RSA", "-keysize", "4096", "-validity", "10000",
			"-dname", `CN=${id}`, "-storepass:env", "PLAY_KEY_PASSWORD", "-keypass:env", "PLAY_KEY_PASSWORD"],
		{ env: { ...process.env, PLAY_KEY_PASSWORD: password }, encoding: "utf8" },
	);
	if (made.error || made.status !== 0) {
		throw new PlayError(`keytool didn't make the key. It comes with Java. ${made.stderr || made.stdout || made.error?.message || ""}`.trim());
	}
	writeFileSync(
		join(root, SIGNING_FILE),
		`storeFile=upload-key.jks\nstorePassword=${password}\nkeyAlias=upload\nkeyPassword=${password}\n`,
		{ mode: 0o600 },
	);
	console.log(`Made upload-key.jks and ${SIGNING_FILE}. Git ignores both.\nKeep a copy of the two somewhere safe. Every upload has to be signed with this key.`);
}

function build(root, apps) {
	// Without the key, Gradle still builds a bundle, and Play turns it away.
	if (!readSigning(root) && !process.env.PLAY_KEYSTORE_FILE) {
		throw new PlayError(`There's no upload key. Run: node scripts/play.mjs key`);
	}
	const gradle = process.platform === "win32" ? "gradlew.bat" : "./gradlew";
	const { status, error } = spawnSync(gradle, apps.map((app) => `:${app.module}:bundleRelease`), {
		cwd: root,
		stdio: "inherit",
		shell: process.platform === "win32",
	});
	if (error || status !== 0) throw new PlayError("The build failed, so nothing was uploaded.");
	for (const app of apps) if (!existsSync(app.bundle)) throw new PlayError(`The build left no ${app.bundle}.`);
}

async function check(root, apps) {
	let isReady = true;
	const line = (ok, text) => {
		isReady &&= ok;
		console.log(`${ok ? "✓" : "✗"} ${text}`);
	};
	for (const app of apps) line(true, `${app.label}: ${app.id} ${app.version} (${app.code})`);
	line(Boolean(readSigning(root) || process.env.PLAY_KEYSTORE_FILE), "An upload key (node scripts/play.mjs key makes one)");
	try {
		const account = readAccount(root);
		line(true, `A Google key: ${account.client_email}`);
		await withEdit({ account, id: apps[0].id, fetch: globalThis.fetch }, async (call) => {
			line(true, "Play Console lets that key change this app");
			const { tracks = [] } = await call("GET", "/tracks");
			if (apps.some((app) => app.kind === "wear")) {
				line(tracks.some((one) => one.track.startsWith("wear:")), "Wear OS is on (Test and release > Advanced settings > Form factors)");
			}
		});
	} catch (error) {
		if (!(error instanceof PlayError)) throw error;
		line(false, error.message);
	}
	if (!isReady) process.exitCode = 1;
}

async function main() {
	const { values, positionals } = parseArgs({
		allowPositionals: true,
		options: {
			track: { type: "string", default: "internal" },
			only: { type: "string" },
			notes: { type: "string" },
			release: { type: "boolean", default: false },
			"dry-run": { type: "boolean", default: false },
			project: { type: "string" },
		},
	});
	const root = values.project ? resolve(values.project) : join(dirname(fileURLToPath(import.meta.url)), "..");
	if (values.only && !Object.hasOwn(APPS, values.only)) throw new PlayError("--only takes phone or wear.");
	const all = readApps(root);
	const apps = values.only ? all.filter((app) => app.kind === values.only) : all;
	if (apps.length === 0) throw new PlayError(`This project has no ${APPS[values.only].module}/ app.`);
	if ((values.notes?.length ?? 0) > 500) throw new PlayError("Play takes up to 500 characters of notes.");

	const [command] = positionals;
	if (command === "key") return makeKey(root, all[0].id);
	if (command === "check") return check(root, apps);
	if (command === "upload") {
		// Found out now, and not after the build.
		const account = readAccount(root);
		build(root, apps);
		return publish({ apps, account, track: values.track, release: values.release, notes: values.notes, dryRun: values["dry-run"] });
	}
	console.log("Use: node scripts/play.mjs key | check | upload [--track internal] [--only phone|wear] [--notes \"...\"] [--release] [--dry-run]");
	process.exitCode = 1;
}

if (process.argv[1] && realpathSync(process.argv[1]) === fileURLToPath(import.meta.url)) {
	main().catch((error) => {
		console.error(error instanceof PlayError || error.code?.startsWith?.("ERR_PARSE_ARGS") ? error.message : error);
		process.exitCode = 1;
	});
}

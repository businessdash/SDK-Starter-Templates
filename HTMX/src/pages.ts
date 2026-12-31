/**
 * Server-rendered feature pages + HTMX fragments (reviews /
 * updates / my-account / services / todos). Each renderer returns an HTML
 * string; "load more" and form posts return fragments the browser swaps in.
 * The store and the cart are in ./store-pages, the plans in ./plans-pages, the
 * blog in ./blog-pages.
 *
 * Response shapes are read defensively — the SDK keeps several surfaces
 * loose/passthrough at 0.9.5.
 */

import {
	TODOS_OBJECT_ID,
	TODO_IMAGES_OBJECT_ID,
	TODO_FORM_SLUG,
} from "../bd.data-model.config";
import { getBd, getBdDataModel, getSession, portalFor } from "./bd";
import { cached } from "./cache";
import { type AccountJob, jobGroups, jobLine, jobName, jobsNotice, REVIEW_FAILED, REVIEW_THANKS } from "./account-work";
// [bd:subscriptions]
import { shortDate } from "./account-work";
// [/bd:subscriptions]
import { html, raw, render, type Raw } from "./html";
import { signInSection } from "./sign-in";
import {
	SESSION_COOKIE,
	errBlock,
	getCookie,
	page,
} from "./layout";

const NOT_CONFIGURED = new Error("BD not configured");

// ── updates ────────────────────────────────────────────────────────

export async function updatesPage(origin: string): Promise<string> {
	const bd = getBd();
	let body: Raw;
	if (!bd) body = errBlock(NOT_CONFIGURED);
	else {
		try {
			// biome-ignore lint: updates is an untyped bundle passthrough at 0.9.5
			const bundle = (await cached("bundle:home:en", ["bd:marketing"], () =>
				bd.marketing.getPageBundle({ pageKey: "home", locale: "en" }),
			)) as any;
			const items = normalizeUpdates(bundle?.updates);
			body = items.length
				? html`<div class="update-grid">${items.map(updateCard)}</div>`
				: html`<p class="muted">No updates posted yet.</p>`;
		} catch (err) {
			body = errBlock(err);
		}
	}
	return page({
		origin,
		title: "Updates",
		description: "News, offers, and events.",
		body: html`<header class="page__head"><h1 class="page__title">Updates</h1></header>${body}`,
	});
}

function normalizeUpdates(updates: any): any[] {
	if (!updates) return [];
	if (Array.isArray(updates)) return updates;
	if (Array.isArray(updates.items)) return updates.items;
	if (Array.isArray(updates.posts)) return updates.posts;
	return [];
}

function updateCard(u: any): Raw {
	const img = u.imageUrl ?? u.image ?? (Array.isArray(u.images) ? u.images[0] : null);
	const text = u.text ?? u.body ?? u.summary ?? "";
	const title = u.title ?? (u.kind ? cap(u.kind) : "Update");
	return html`<article class="update-card">
		${img ? html`<img class="update-card__img" src="${img}" alt="" loading="lazy" />` : ""}
		<div class="update-card__body">
			${u.kind ? html`<span class="update-card__kind">${cap(u.kind)}</span>` : ""}
			<h3 class="update-card__title">${title}</h3>
			${text ? html`<p class="update-card__text">${text}</p>` : ""}
			${u.link ? html`<a class="update-card__link" href="${u.link}">Read more →</a>` : ""}
		</div>
	</article>`;
}

function cap(s: any): string {
	const str = String(s);
	return str.charAt(0).toUpperCase() + str.slice(1);
}

/** Any address the site doesn't have. */
export async function notFoundPage(origin: string): Promise<string> {
	return page({
		origin,
		title: "Page not found",
		body: html`<h1 class="page__title">Page not found</h1>
			<p class="page__sub">There is nothing at this address.</p>
			<p><a class="btn" href="/">Back to the home page</a></p>`,
	});
}

// ── parallel pages (programmatic SEO) ──────────────────────────────

export async function servicesPage(origin: string): Promise<string> {
	const bd = getBd();
	let body: Raw;
	if (!bd) body = errBlock(NOT_CONFIGURED);
	else {
		try {
			const res = (await bd.parallelPages.listVariants("service-area")) as any;
			const variants = res?.variants ?? res?.items ?? [];
			body = variants.length
				? html`<ul class="variant-list">${variants.map((v: any) => {
						const s = v.slugs ?? v.params ?? v;
						const service = s.service ?? v.service ?? "";
						const area = s.area ?? v.area ?? "";
						const href = v.url ?? `/services/${encodeURIComponent(service)}/${encodeURIComponent(area)}`;
						return html`<li><a href="${href}">${v.title ?? `${service} — ${area}`}</a></li>`;
					})}</ul>`
				: html`<p class="muted">No parallel pages generated yet.</p>`;
		} catch (err) {
			body = errBlock(err);
		}
	}
	return page({
		origin,
		title: "Service areas",
		description: "Programmatic-SEO pages, one per service × area.",
		body: html`<header class="page__head"><h1 class="page__title">Service areas</h1></header>${body}`,
	});
}

export async function serviceAreaPage(origin: string, service: string, area: string): Promise<string> {
	const bd = getBd();
	let body: Raw;
	let title = `${service} in ${area}`;
	if (!bd) body = errBlock(NOT_CONFIGURED);
	else {
		try {
			const res = (await bd.parallelPages.render("service-area", { service, area })) as any;
			const meta = res?.meta ?? {};
			if (meta.title) title = meta.title;
			const bdy = res?.body;
			body = html`<a class="backlink" href="/services">← All areas</a>
				<h1 class="page__title">${meta.title ?? `${service} in ${area}`}</h1>
				${meta.description ? html`<p class="page__sub">${meta.description}</p>` : ""}
				${typeof bdy === "string" && bdy.trim() ? raw(bdy) : bdy && typeof bdy === "object" ? html`<pre class="parallel-body parallel-body--json">${JSON.stringify(bdy, null, 2)}</pre>` : ""}`;
		} catch (err) {
			body = errBlock(err);
		}
	}
	return page({ origin, title, body });
}

// ── customer portal ────────────────────────────────────────────────

/** /my-account with the sign-in screen in it — also a no-script form post's answer. */
export function signInPage(origin: string, section: Raw): Promise<string> {
	return page({
		origin,
		title: "My account",
		body: html`<header class="page__head"><h1 class="page__title">My account</h1></header>${section}`,
	});
}

export async function myAccountPage(url: URL, sessionCookie: string | null): Promise<string> {
	const origin = url.origin;
	const session = await getSession(sessionCookie);
	let body: Raw;
	if (!session) {
		// The business's own sign-in screen (name, logo and brand colours from
		// BD), rendered here: password, emailed codes, and "Continue with
		// Google / Apple / GitHub / Discord" — WorkOS underneath, through
		// /api/bd-auth, which sets the session cookie. See src/sign-in.ts.
		return signInPage(origin, await signInSection(origin, url));
	} else {
		const portal = portalFor(session);
		// Null when they can't be read: the page says so, and shows the rest.
		const work = await portal.getWork().catch(() => null);
		const notice = jobsNotice(work);
		const u = session.user;
		let plan: Raw = raw("");
		// [bd:subscriptions]
		const held = await portal
			.getSubscription()
			.then((r) => r.subscription)
			.catch(() => null);
		plan = planSection(held, url.searchParams.get("plan"));
		// [/bd:subscriptions]
		body = html`<header class="page__head"><h1 class="page__title">My account</h1></header>
			<div class="account-head">
				<p>${u.firstName ? `Welcome back, ${u.firstName}.` : "Your jobs, quotes, and invoices live here."}</p>
				<a class="btn btn--ghost btn--sm" href="/api/bd-auth/sign-out">Sign out</a>
			</div>
			${plan}
			${notice ? html`<div class="bd-empty account__section">${notice}</div>` : jobGroups(work?.jobs ?? []).map(jobSection)}
			<p class="muted"><a href="/api/bd-auth/delete-account">Delete my account</a></p>`;
	}
	return page({ origin, title: "My account", body });
}

/** Current or past jobs, each with its review form. */
function jobSection(group: ReturnType<typeof jobGroups<AccountJob>>[number]): Raw {
	return html`<section class="account__section">
		<h2 class="account__sectionTitle">${group.title}</h2>
		<ul class="account__list">${group.jobs.map(
			(job) => html`<li class="bd-card account-job">
				<div class="account-job__head">
					<div>
						<h3>${jobName(job)}</h3>
						<p class="account-job__meta">${jobLine(job)}</p>
					</div>
					<span class="bd-badge ${group.completed ? "" : "bd-badge--active"}">${group.completed ? "Completed" : "In progress"}</span>
				</div>
				<details class="account-job__review">
					<summary>★ Leave a review</summary>
					<form class="account-job__form" id="review-${job.id}" hx-post="/account/review" hx-target="find .account-job__error" hx-swap="innerHTML" hx-disabled-elt="find button">
						<input type="hidden" name="jobId" value="${job.id}" />
						<label><span class="bd-label">Rating</span>
							<select class="bd-select" name="rating">${[5, 4, 3, 2, 1].map((n) => html`<option value="${n}">${"★".repeat(n)} (${n})</option>`)}</select>
						</label>
						<label><span class="bd-label">Title (optional)</span>
							<input class="bd-input" name="title" maxlength="200" />
						</label>
						<label><span class="bd-label">Your review</span>
							<textarea class="bd-textarea" name="body" maxlength="5000" required></textarea>
						</label>
						<button class="bd-btn" type="submit">Submit review</button>
						<p class="account-job__error"></p>
					</form>
				</details>
			</li>`,
		)}</ul>
	</section>`;
}

// [bd:subscriptions]
type Plan = Awaited<ReturnType<ReturnType<typeof portalFor>["getSubscription"]>>["subscription"];

/**
 * Their plan, with Cancel, or Keep my plan while a cancel is pending. `result`
 * is what the last change did; it wins over the stored status, which lags
 * until the payment provider confirms.
 */
function planSection(plan: Plan, result: string | null): Raw {
	const cancelPending = result === "cancelled" ? true : result === "resumed" ? false : (plan?.cancelledButActive ?? false);
	const until = shortDate(plan?.expiresAt);
	let body: Raw;
	if (!plan?.hasAccess) {
		body = html`<p class="account-job__meta">You don't have a plan yet.</p>
			<a class="bd-btn" href="/subscriptions">See plans</a>`;
	} else {
		const line =
			plan.type === "lifetime"
				? "Yours for good. Nothing renews."
				: cancelPending
					? `It won't renew. You keep everything${until ? ` until ${until}` : ""}.`
					: until
						? `Renews ${until}.`
						: "Renews automatically.";
		body = html`<div class="account-job__head">
				<h3>${plan.plan?.name ?? "Subscription"}</h3>
				<span class="bd-badge ${cancelPending ? "" : "bd-badge--active"}">${cancelPending ? "Cancelled" : "Active"}</span>
			</div>
			<p class="account-job__meta">${line}</p>
			${plan.type === "lifetime" ? "" : html`<form method="post" action="/account/plan">
				<input type="hidden" name="intent" value="${cancelPending ? "resume" : "cancel"}" />
				<button class="bd-btn ${cancelPending ? "" : "bd-btn--ghost"}" type="submit">${cancelPending ? "Keep my plan" : "Cancel plan"}</button>
			</form>`}
			<p><a class="btn" href="/members">Members page</a></p>`;
	}
	return html`<section class="account__section">
		<h2 class="account__sectionTitle">Your plan</h2>
		<div class="bd-card account-job">${body}
			${result === "error" ? html`<p class="account-job__error">We couldn't change your plan. Please try again.</p>` : ""}
		</div>
	</section>`;
}

/** POST /account/plan: cancel at the end of the paid period, or take that back. */
export async function changePlan(req: Request): Promise<Response> {
	const session = await getSession(getCookie(req, SESSION_COOKIE));
	const intent = (await req.formData()).get("intent");
	let result = "error";
	if (session && (intent === "cancel" || intent === "resume")) {
		try {
			const portal = portalFor(session);
			await (intent === "cancel" ? portal.cancelSubscription() : portal.resumeSubscription());
			result = intent === "cancel" ? "cancelled" : "resumed";
		} catch {
			result = "error";
		}
	}
	return new Response(null, { status: 303, headers: { Location: `/my-account?plan=${result}`, "Cache-Control": "no-store" } });
}
// [/bd:subscriptions]

const REVIEW_HEADERS = { "Content-Type": "text/html; charset=utf-8", "Cache-Control": "no-store" };
const JOB_ID = /^[0-9a-f-]{36}$/i;

/** POST /account/review: thanks in place of the form, or a problem under it. */
export async function submitReviewFragment(req: Request): Promise<Response> {
	const problem = (message: string) => new Response(render(html`${message}`), { headers: REVIEW_HEADERS });
	const session = await getSession(getCookie(req, SESSION_COOKIE));
	if (!session) return problem("Please sign in first.");
	const form = await req.formData();
	const text = String(form.get("body") ?? "").trim();
	if (!text) return problem("Please write a few words.");
	try {
		const title = String(form.get("title") ?? "").trim();
		const jobId = String(form.get("jobId") ?? "");
		await portalFor(session).submitReview({
			rating: Number(form.get("rating") ?? 5),
			body: text,
			...(title ? { title } : {}),
			...(jobId ? { jobId } : {}),
		});
		// The thanks takes the form's place.
		return new Response(render(html`<p class="account-job__sent">${REVIEW_THANKS}</p>`), {
			headers: { ...REVIEW_HEADERS, ...(JOB_ID.test(jobId) ? { "HX-Retarget": `#review-${jobId}`, "HX-Reswap": "outerHTML" } : {}) },
		});
	} catch {
		return problem(REVIEW_FAILED);
	}
}

// ── todos (custom-collections demo) ────────────────────────────────
//
// The relational custom-collections demo declared in
// `bd.data-model.config.ts`: a `todos` collection plus `todoImages`, whose
// `todo` field is a RELATION back to `todos`.
//
// READ: the SDK's documented custom-database read path —
// `dataModel.listRecords({ object })` — for both collections, joined here.
// Relations come back as LINKS (`relations.todo` on each image is
// `[{ recordId, object }]`, not an embedded row), so the join is: list both
// objects, then group images by the todo record they point at.
//
// WRITE: submitting the generated "Todo Form" (slug `todo-form`) via
// `bd.forms.submit(...)` — forms are the SDK's documented create path for
// custom collections; there is no direct row-write surface.
//
// Both tables use row-level security: each signed-in customer reads only
// their own todos (the read carries their session) and owns the ones they
// add. Signed-out visitors are asked to sign in.

type TodoImage = { url: string; alt: string | null; label: string | null };
type TodoItem = {
	id: string;
	title: string;
	done: boolean;
	notes: string | null;
	images: TodoImage[];
};

function asOptionalText(value: unknown): string | null {
	return typeof value === "string" && value.length > 0 ? value : null;
}

async function readTodos(sessionToken: string): Promise<
	{ available: true; todos: TodoItem[] } | { available: false; reason: string }
> {
	const dataModel = getBdDataModel(sessionToken);
	if (!dataModel) {
		return { available: false, reason: "BD isn't configured — see .env.example." };
	}
	const [todosRes, imagesRes] = await Promise.all([
		dataModel.listRecords({ object: TODOS_OBJECT_ID, limit: 50 }),
		dataModel.listRecords({ object: TODO_IMAGES_OBJECT_ID, limit: 200 }),
	]);
	if (!todosRes.available || !imagesRes.available) {
		return {
			available: false,
			reason:
				"Custom objects aren't available on this org's plan, or the model hasn't been promoted yet.",
		};
	}
	// Group images by the todo each one's RELATION field links to.
	const imagesByTodo = new Map<string, TodoImage[]>();
	for (const record of imagesRes.records) {
		const url = record.fields["url"];
		if (typeof url !== "string" || url.length === 0) continue;
		const image: TodoImage = {
			url,
			alt: asOptionalText(record.fields["alt"]),
			label: asOptionalText(record.fields["label"]),
		};
		for (const link of record.relations["todo"] ?? []) {
			const bucket = imagesByTodo.get(link.recordId) ?? [];
			bucket.push(image);
			imagesByTodo.set(link.recordId, bucket);
		}
	}
	return {
		available: true,
		todos: todosRes.records.map((record) => ({
			id: record.id,
			title: typeof record.fields["title"] === "string" ? record.fields["title"] : "(untitled)",
			done: record.fields["done"] === true,
			notes: asOptionalText(record.fields["notes"]),
			images: imagesByTodo.get(record.id) ?? [],
		})),
	};
}

function todoCard(todo: TodoItem): Raw {
	return html`<li class="card todo-item">
		<div class="todo-item__head">
			<span>${todo.done ? "✓" : "○"}</span>
			<strong class="${todo.done ? "todo-item__title todo-item__title--done" : "todo-item__title"}">${todo.title}</strong>
		</div>
		${todo.notes ? html`<p class="muted">${todo.notes}</p>` : ""}
		${
			todo.images.length
				? html`<div class="todo-item__images">${todo.images.map(
						(image) =>
							html`<figure class="todo-item__figure">
								<img class="todo-item__img" src="${image.url}" alt="${image.alt ?? image.label ?? todo.title}" loading="lazy" width="112" height="112" style="object-fit:cover;border-radius:0.5rem;" />
								${image.label ? html`<figcaption>${image.label}</figcaption>` : ""}
							</figure>`,
					)}</div>`
				: ""
		}
	</li>`;
}

/** The swappable region: create form + list. `hx-post` re-renders it whole. */
async function todosRegion(
	sessionCookie: string | null,
	message?: { text: string; error: boolean },
): Promise<Raw> {
	const session = await getSession(sessionCookie);
	if (!session) {
		return html`<div id="todos-region">
			<p class="muted">Your todos are private to you. <a href="/my-account">Sign in</a> to see and add yours.</p>
		</div>`;
	}
	let listBlock: Raw;
	try {
		const result = await readTodos(session.token);
		if (!result.available) listBlock = html`<p class="muted">${result.reason}</p>`;
		else if (result.todos.length === 0)
			listBlock = html`<p class="muted">No todos yet — add the first one.</p>`;
		else
			listBlock = html`<ul class="todo-list" style="list-style:none;margin:0;padding:0;display:flex;flex-direction:column;gap:1rem;">${result.todos.map(todoCard)}</ul>`;
	} catch (err) {
		listBlock = errBlock(err);
	}
	return html`<div id="todos-region">
		<form class="card todo-form" hx-post="/todos" hx-target="#todos-region" hx-swap="outerHTML" style="display:flex;flex-direction:column;gap:0.5rem;padding:1.25rem;margin-bottom:1.5rem;">
			<label for="todo-title"><strong>Title</strong></label>
			<input id="todo-title" name="title" placeholder="What needs doing?" required />
			<label for="todo-notes"><strong>Notes (optional)</strong></label>
			<textarea id="todo-notes" name="notes" rows="2"></textarea>
			<button class="btn btn--primary" type="submit">Add todo</button>
			${message ? html`<p class="${message.error ? "error" : "muted"}">${message.text}</p>` : ""}
		</form>
		${listBlock}
	</div>`;
}

export async function todosPage(origin: string, sessionCookie: string | null): Promise<string> {
	return page({
		origin,
		title: "Todos",
		description:
			"A relational custom-collections demo — todos and their images live in your BD custom database.",
		body: html`<header class="page__head">
				<h1 class="page__title">Todos</h1>
				<p class="muted">
					A relational custom-collections demo — todos and their images live in
					your BD custom database.
				</p>
			</header>
			${await todosRegion(sessionCookie)}`,
	});
}

/** POST /todos — create via the generated "Todo Form", re-render the region. */
export async function todosCreateFragment(req: Request): Promise<string> {
	const sessionCookie = getCookie(req, SESSION_COOKIE);
	const bd = getBd();
	if (!bd) {
		return render(
			await todosRegion(sessionCookie, { text: "BD isn't configured — see .env.example.", error: true }),
		);
	}
	const form = await req.formData();
	const title = String(form.get("title") ?? "").trim();
	const notes = String(form.get("notes") ?? "").trim();
	if (!title) {
		return render(await todosRegion(sessionCookie, { text: "Title is required.", error: true }));
	}
	// Keyed by each field's output key — `validateFormSubmission` accepts
	// output keys (preferred) or legacy field ids.
	const result = await bd.forms.submit(
		TODO_FORM_SLUG,
		{ title, ...(notes ? { notes } : {}) },
		// The signed-in customer owns the new todo (row-level security).
		sessionCookie ? { sessionToken: sessionCookie } : {},
	);
	if (!result.ok) {
		const text =
			result.reason === "not_found"
				? `Couldn't add that todo — is the generated "Todo Form" Live?`
				: result.message;
		return render(await todosRegion(sessionCookie, { text, error: true }));
	}
	return render(await todosRegion(sessionCookie, { text: "Added.", error: false }));
}

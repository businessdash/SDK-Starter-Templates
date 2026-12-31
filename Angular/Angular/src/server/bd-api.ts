/**
 * BD server endpoints, mounted on the Express SSR app.
 *
 * These are the ONLY surfaces that touch the API key. The Angular browser
 * app calls them with plain `fetch` (see `src/app/lib/bd-api.client.ts`).
 * That keeps the key server-side while still giving the SPA live BD data
 * and cart/coupon/review mutations.
 *
 * Routes mounted:
 *   GET  /api/bd/home              marketing bundle → hero/about/services/
 *                                    reviews-config/banner/updates (cached)
 * [bd:blog]
 *   GET  /api/bd/blog              recent posts (the home section)
 *   GET  /api/bd/blog/posts        a page of posts (?limit, ?cursor, ?categoryId)
 *   GET  /api/bd/blog/categories   the blog's categories
 *   GET  /api/bd/blog/tags         the tags in use
 *   GET  /api/bd/blog/post/:slug   one post, its HTML made safe, with likes + comments
 *   POST /api/bd/blog/post/:slug/like     like or unlike (signed in)
 *   POST /api/bd/blog/post/:slug/comment  comment (signed in)
 * [/bd:blog]
 * [bd:store]
 *   GET  /api/bd/store/products    storefront list (?cursor, ?categoryId)
 *   GET  /api/bd/store/products-meta filterable grid + facets (search,
 *                                    category, price, rating, sort, limit)
 *   GET  /api/bd/store/categories  product categories for the sidebar
 *   GET  /api/bd/store/products/:id  product detail
 *   GET  /api/bd/store/products/:id/reviews   approved reviews + aggregate
 *   GET  /api/bd/store/products/:id/related   "you may also like"
 *   GET  /api/bd/store/products/:id/addons    companion cross-sell rail
 * [/bd:store]
 * [bd:subscriptions]
 *   GET  /api/bd/subscriptions     the plans page (?billing=year)
 *   POST /api/bd/subscriptions/:id/checkout  → { url } Stripe, { signIn } or { error }
 *   GET  /members                  sends anyone without a plan elsewhere
 *   GET  /api/bd/members           the members page's content, or { href }
 *   POST /api/bd/portal/plan       cancel the plan, or take the cancel back
 * [/bd:subscriptions]
 * [bd:store]
 *   GET  /api/bd/cart              current visitor cart snapshot
 *   POST /api/bd/cart/items        add item
 *   POST /api/bd/cart/add          add with options, for <bd-product> → { ok, itemCount }
 *   PATCH/api/bd/cart/items/:id    set quantity (0 removes)
 *   DELETE /api/bd/cart/items/:id  remove item
 *   POST /api/bd/cart/coupon       apply coupon
 *   DELETE /api/bd/cart/coupon     remove coupon
 *   POST /api/bd/cart/clear        empty cart
 *   POST /api/bd/checkout/start    → { url } Stripe Checkout
 * [/bd:store]
 *   POST /api/bd/contact           submit the contact form
 *   GET  /api/bd/reviews           reviews wall page (?offset, ?limit)
 *   GET  /api/bd/reviews/page      the reviews page's data (?source, ?shown)
 *   POST /api/bd/reviews/write     write a review (signed-in customer)
 *   GET  /api/bd/portal/me         signed-in customer + work bundle
 *   POST /api/bd/portal/review     submit a customer review
 * [bd:booking]
 *   GET  /api/bd/scheduling/…      event types, open slots, book
 * [/bd:booking]
 *   POST /api/bd/services/:service/:area  parallel-page render
 *   ALL  /api/bd-auth/{*splat}     WorkOS auth handler (sign-in/out/callback…)
 *   POST /api/bd/revalidate        BD → consumer cache-purge webhook
 *   GET  /sitemap.xml, /robots.txt   proxied from the BD platform
 *
 * Every handler degrades gracefully when BD env is unset.
 */

import type { Express, Request as ExRequest, Response as ExResponse } from "express";
import express from "express";
// [bd:store]
import { randomUUID } from "node:crypto";
// [/bd:store]
import { createAuthHandler } from "@businessdash/sdk";
import { createGenericRevalidateHandler } from "@businessdash/sdk/adapters/revalidate";
import { llmsTxtHandler } from "@businessdash/sdk/distribution";
import { mcpHandler, mcpManifestHandler } from "@businessdash/sdk/mcp";

import {
	TODOS_OBJECT_ID,
	TODO_IMAGES_OBJECT_ID,
	TODO_FORM_SLUG,
} from "../../bd.data-model.config";
import {
	getBd,
	getBdDataModel,
	getBdEnv,
	getBdHostBase,
	cached,
	invalidateTags,
	runGuarded,
	getPageBundle,
	sectionData,
	readSession,
	portalForSession,
	SESSION_COOKIE,
} from "./bd-server";
// [bd:store]
import { VISITOR_COOKIE, VISITOR_MAX_AGE_SECONDS } from "./bd-server";
// [/bd:store]
// [bd:subscriptions]
import { customerPaywall, loadPlans, startPlanCheckout } from "./bd-server";
import { membersPage } from "./members";
// [/bd:subscriptions]
// [bd:blog]
import { readingMinutes, safePostHtml } from "../app/shop/blog";
// [/bd:blog]
import { checkReview } from "../app/shop/reviews";
import { loadReviewsPage } from "../app/shop/reviews-page";

// ── Cookie helpers (no cookie-parser dependency) ───────────────────

function readCookie(req: ExRequest, name: string): string | null {
	const header = req.headers.cookie;
	if (!header) return null;
	for (const part of header.split(";")) {
		const idx = part.indexOf("=");
		if (idx === -1) continue;
		if (part.slice(0, idx).trim() === name) {
			return decodeURIComponent(part.slice(idx + 1).trim());
		}
	}
	return null;
}

// [bd:store]
function setVisitorCookie(res: ExResponse, token: string): void {
	res.append(
		"Set-Cookie",
		`${VISITOR_COOKIE}=${token}; Path=/; HttpOnly; SameSite=Lax; Max-Age=${VISITOR_MAX_AGE_SECONDS}`,
	);
}

/** Read the visitor token, minting + persisting one on first mutation. */
function ensureVisitorToken(req: ExRequest, res: ExResponse): string {
	const existing = readCookie(req, VISITOR_COOKIE);
	if (existing) return existing;
	const token = randomUUID();
	setVisitorCookie(res, token);
	return token;
}
// [/bd:store]

// ── Web Request <-> Node bridge (for the auth handler) ─────────────
//
// createAuthHandler returns web-standard (request: Request) => Response
// handlers. We build a web Request from the Express req, run the handler,
// then write the web Response back to the Express res — preserving the
// redirects and Set-Cookie headers the provider sign-ins depend on.

function nodeToWebRequest(req: ExRequest): Request {
	const proto = (req.headers["x-forwarded-proto"] as string) || req.protocol || "http";
	const host = req.headers.host ?? "localhost";
	const url = `${proto}://${host}${req.originalUrl}`;
	const headers = new Headers();
	for (const [k, v] of Object.entries(req.headers)) {
		if (Array.isArray(v)) v.forEach((vv) => headers.append(k, vv));
		else if (v != null) headers.set(k, v);
	}
	const hasBody = req.method !== "GET" && req.method !== "HEAD";
	return new Request(url, {
		method: req.method,
		headers,
		body: hasBody && req.body != null ? bodyToString(req.body) : undefined,
	});
}

function bodyToString(body: unknown): string | undefined {
	if (body == null) return undefined;
	if (typeof body === "string") return body;
	if (Buffer.isBuffer(body)) return body.toString("utf8");
	try {
		return JSON.stringify(body);
	} catch {
		return undefined;
	}
}

async function writeWebResponse(web: Response, res: ExResponse): Promise<void> {
	res.status(web.status);
	web.headers.forEach((value, key) => {
		// Set-Cookie can repeat; append rather than overwrite.
		if (key.toLowerCase() === "set-cookie") res.append("Set-Cookie", value);
		else res.setHeader(key, value);
	});
	const text = await web.text();
	res.send(text);
}

// ── Bundle → home payload (presentation-friendly, server-mapped) ───

async function buildHomePayload() {
	const bundle = await getPageBundle("home", "en");
	if (!bundle) return { configured: false } as const;

	const hero = sectionData<{
		headline?: string;
		subheadline?: string;
		ctaText?: string;
		ctaLink?: string;
	}>(bundle, "hero");
	const about = sectionData<{ heading?: string; body?: string }>(bundle, "about");
	const services = sectionData<{
		heading?: string;
		items?: Array<{ type: string; description: string; link?: string }>;
	}>(bundle, "services");
	const reviewsCfg = sectionData<{ heading?: string; subheading?: string }>(
		bundle,
		"reviews",
	);

	// banner + updates are typed passthroughs on the bundle (0.9.5+).
	const banner = (bundle as { banner?: unknown }).banner ?? null;
	const updates = (bundle as { updates?: { items?: unknown[] } }).updates ?? null;
	const reviews = (bundle as { reviews?: unknown }).reviews ?? null;

	return {
		configured: true,
		hero,
		about,
		services,
		reviewsCfg,
		banner,
		updates: updates?.items ?? [],
		reviews,
		seo: (bundle as { seo?: unknown }).seo ?? null,
	};
}

// ── Mount everything onto the app ──────────────────────────────────

export function mountBdApi(app: Express): void {
	const env = getBdEnv();

	// The revalidate webhook's HMAC is computed over the RAW request body,
	// so capture it verbatim BEFORE the JSON parser would mutate it. We mount
	// this route here (ahead of express.json) and store the exact bytes.
	if (env?.revalidationSecret) {
		const revalidate = createGenericRevalidateHandler({
			secret: env.revalidationSecret,
			onTagsRevalidated: (tags) => {
				invalidateTags(tags);
			},
		});
		app.post(
			"/api/bd/revalidate",
			express.text({ type: "*/*" }),
			async (req, res) => {
				const raw = typeof req.body === "string" ? req.body : "";
				const sig = (req.headers["x-bd-signature"] as string) ?? "";
				const web = new Request(
					`http://localhost${req.originalUrl}`,
					{ method: "POST", headers: { "x-bd-signature": sig }, body: raw },
				);
				const out = await revalidate(web);
				await writeWebResponse(out, res);
			},
		);
	} else {
		app.post("/api/bd/revalidate", (_req, res) => {
			res.status(503).json({ ok: false, reason: "revalidation_secret_unset" });
		});
	}

	app.use(express.json());
	app.use(express.urlencoded({ extended: false }));

	// ---- Public config (browser-safe; NEVER the server API key) -----
	// Analytics posts from the browser and needs a key for the ingest
	// endpoint. We deliberately keep the powerful server key out of the
	// bundle and expose ONLY an explicitly-public, write-scoped analytics
	// key (set BD_PUBLIC_ANALYTICS_KEY if you want client analytics).
	// Unset → analytics quietly stays off.
	app.get("/api/bd/public-config", (_req, res) => {
		const e = getBdEnv();
		const analyticsKey = process.env["BD_PUBLIC_ANALYTICS_KEY"] || null;
		if (!e || !analyticsKey) {
			res.json({ analytics: null });
			return;
		}
		res.json({
			analytics: { siteId: e.siteId, baseUrl: e.baseUrl, apiKey: analyticsKey },
		});
	});

	// ---- Home / marketing bundle ------------------------------------
	app.get("/api/bd/home", async (_req, res) => {
		const result = await runGuarded(buildHomePayload);
		if (!result.ok && result.suspended) {
			res.status(503).json({ unavailable: true, reason: result.reason });
			return;
		}
		res.json(result.ok ? result.data : { configured: false });
	});

	// [bd:blog]
	// ---- Blog -------------------------------------------------------
	app.get("/api/bd/blog", async (_req, res) => {
		const bd = getBd();
		if (!bd) {
			res.json({ items: [] });
			return;
		}
		const env = getBdEnv()!;
		const out = await runGuarded(() =>
			cached(`blog:${env.siteId}`, ["bd:blog"], () =>
				bd.blog.listPosts({ limit: 6 }),
			),
		);
		res.json(out.ok ? { items: out.data.items } : { items: [] });
	});

	// A page of posts: ?limit (up to 50), ?cursor, ?categoryId.
	app.get("/api/bd/blog/posts", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.json({ items: [], nextCursor: null });
			return;
		}
		const limit = Math.min(50, Math.max(1, Number(req.query["limit"]) || 12));
		const cursorRaw = Number(req.query["cursor"]);
		const cursor = Number.isFinite(cursorRaw) && req.query["cursor"] !== undefined ? cursorRaw : null;
		const categoryId = typeof req.query["categoryId"] === "string" && req.query["categoryId"] ? req.query["categoryId"] : undefined;
		const out = await runGuarded(() =>
			cached(`blog:posts:${limit}:${cursor ?? ""}:${categoryId ?? ""}`, ["bd:blog"], () =>
				bd.blog.listPosts({ limit, cursor, ...(categoryId ? { categoryId } : {}) }),
			),
		);
		if (!out.ok && out.suspended) {
			res.status(503).json({ unavailable: true, reason: out.reason });
			return;
		}
		res.json(out.ok ? out.data : { items: [], nextCursor: null });
	});

	app.get("/api/bd/blog/categories", async (_req, res) => {
		const bd = getBd();
		if (!bd) {
			res.json({ items: [] });
			return;
		}
		const out = await runGuarded(() => cached("blog:categories", ["bd:blog"], () => bd.blog.listCategories()));
		res.json(out.ok ? out.data : { items: [] });
	});

	app.get("/api/bd/blog/tags", async (_req, res) => {
		const bd = getBd();
		if (!bd) {
			res.json({ items: [] });
			return;
		}
		const out = await runGuarded(() => cached("blog:tags", ["bd:blog"], () => bd.blog.listTags()));
		res.json(out.ok ? out.data : { items: [] });
	});

	// One post, ready for the page: its HTML is rebuilt from an allowlist here
	// (`safePostHtml`), so only that reaches the browser. Likes and comments
	// come along; `liked` and `signedIn` are this visitor's own.
	app.get("/api/bd/blog/post/:slug", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.status(404).json({ error: "unconfigured" });
			return;
		}
		const slug = req.params["slug"];
		const found = await runGuarded(() =>
			cached(`blog:post:${slug}`, ["bd:blog", `bd:blog:${slug}`], () => bd.blog.getPost(slug)),
		);
		if (!found.ok) {
			res.status(found.suspended ? 503 : 404).json({ error: found.reason });
			return;
		}
		const session = await readSession(readCookie(req, SESSION_COOKIE)).catch(() => null);
		const [likes, comments] = await Promise.all([
			(session ? bd.blog.withSession(session.token) : bd.blog).likeStatus(slug).catch(() => null),
			bd.blog.listComments(slug, { limit: 50 }).catch(() => ({ items: [] })),
		]);
		const { post, access } = found.data;
		res.json({
			post: {
				title: post.title,
				slug: post.slug,
				excerpt: post.excerpt,
				imageUrl: post.imageUrl,
				publishedAt: post.publishedAt,
				authorName: post.authorName,
				authorAvatarUrl: post.authorAvatarUrl,
				tags: post.tags,
				ctaLabel: post.ctaLabel,
				ctaHref: post.ctaHref,
				ctaDescription: post.ctaDescription,
			},
			html: access === "paywall" ? "" : safePostHtml(post.content),
			minutes: readingMinutes(post.content),
			paywalled: access === "paywall",
			likes: likes ?? { liked: false, likesCount: post.likes },
			comments: comments.items,
			signedIn: session !== null,
		});
	});

	// Like or unlike, for the signed-in customer: { liked, likesCount } or { error }.
	app.post("/api/bd/blog/post/:slug/like", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.status(503).json({ error: "The blog isn't connected yet." });
			return;
		}
		// A JSON body only: a form on another site can't send one.
		if (!req.is("application/json")) {
			res.status(415).json({ error: "Send JSON." });
			return;
		}
		const token = readCookie(req, SESSION_COOKIE);
		if (!token) {
			res.status(401).json({ error: "Sign in to like posts." });
			return;
		}
		try {
			res.json(await bd.blog.withSession(token).toggleLike(req.params["slug"]));
		} catch {
			res.status(502).json({ error: "Couldn't save your like. Try again." });
		}
	});

	// { content } in; out, whether it shows now or waits for approval, and the
	// comments as they are now.
	app.post("/api/bd/blog/post/:slug/comment", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.status(503).json({ ok: false, error: "The blog isn't connected yet." });
			return;
		}
		if (!req.is("application/json")) {
			res.status(415).json({ ok: false, error: "Send JSON." });
			return;
		}
		const token = readCookie(req, SESSION_COOKIE);
		if (!token) {
			res.status(401).json({ ok: false, error: "Sign in to comment." });
			return;
		}
		const raw: unknown = req.body?.content;
		const content = typeof raw === "string" ? raw.trim() : "";
		if (!content) {
			res.status(400).json({ ok: false, error: "Write something first." });
			return;
		}
		if (content.length > 5000) {
			res.status(400).json({ ok: false, error: "Comments are up to 5,000 characters." });
			return;
		}
		const slug = req.params["slug"];
		try {
			const posted = await bd.blog.withSession(token).postComment(slug, { content });
			const comments = await bd.blog.listComments(slug, { limit: 50 });
			res.json({ ok: true, approved: posted.moderation.isApproved, comments: comments.items });
		} catch {
			res.status(502).json({ ok: false, error: "Couldn't post your comment. Try again." });
		}
	});
	// [/bd:blog]

	// [bd:store]
	// ---- Storefront -------------------------------------------------
	app.get("/api/bd/store/products", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.json({ items: [], nextCursor: null, configured: false });
			return;
		}
		const env = getBdEnv()!;
		const cursor = req.query["cursor"] ? Number(req.query["cursor"]) : undefined;
		const categoryId = (req.query["categoryId"] as string) || undefined;
		const out = await runGuarded(() =>
			cached(
				`products:${env.siteId}:${cursor ?? 0}:${categoryId ?? ""}`,
				["bd:catalog"],
				() => bd.storefront.listProducts({ limit: 12, cursor, categoryId }),
			),
		);
		if (!out.ok && out.suspended) {
			res.status(503).json({ unavailable: true, reason: out.reason });
			return;
		}
		res.json(out.ok ? { ...out.data, configured: true } : { items: [], nextCursor: null });
	});

	// Filterable listing grid + facets (categoryCounts, priceRange) + richer
	// per-card price/ratings/badges — the data behind the platform-style shop.
	// Reads search/categoryId/minPriceCents/maxPriceCents/minRating/sort/limit
	// from the query string and degrades to an empty facet shape on error.
	app.get("/api/bd/store/products-meta", async (req, res) => {
		const bd = getBd();
		const empty = {
			items: [],
			categoryCounts: [],
			priceRange: { minDollars: 0, maxDollars: 0 },
		};
		if (!bd) {
			res.json({ ...empty, configured: false });
			return;
		}
		const env = getBdEnv()!;
		const q = req.query;
		const search = (q["search"] as string) || undefined;
		const categoryId = (q["categoryId"] as string) || undefined;
		const minPriceCents = q["minPriceCents"] ? Number(q["minPriceCents"]) : undefined;
		const maxPriceCents = q["maxPriceCents"] ? Number(q["maxPriceCents"]) : undefined;
		const minRating = q["minRating"] ? Number(q["minRating"]) : undefined;
		const sortRaw = (q["sort"] as string) || undefined;
		const sorts = ["featured", "newest", "price-asc", "price-desc", "rating-desc"] as const;
		const sort = sorts.find((s) => s === sortRaw);
		const limit = q["limit"] ? Number(q["limit"]) : 24;
		const key = `products-meta:${env.siteId}:${search ?? ""}:${categoryId ?? ""}:${minPriceCents ?? ""}:${maxPriceCents ?? ""}:${minRating ?? ""}:${sort ?? ""}:${limit}`;
		const out = await runGuarded(() =>
			cached(key, ["bd:catalog"], () =>
				bd.storefront.listProductsWithMeta({
					limit,
					...(search ? { search } : {}),
					...(categoryId ? { categoryId } : {}),
					...(minPriceCents != null ? { minPriceCents } : {}),
					...(maxPriceCents != null ? { maxPriceCents } : {}),
					...(minRating != null ? { minRating } : {}),
					...(sort ? { sort } : {}),
				}),
			),
		);
		if (!out.ok && out.suspended) {
			res.status(503).json({ unavailable: true, reason: out.reason });
			return;
		}
		res.json(out.ok ? { ...out.data, configured: true } : empty);
	});

	// Product categories for the storefront sidebar (id + name + description).
	app.get("/api/bd/store/categories", async (_req, res) => {
		const bd = getBd();
		if (!bd) {
			res.json({ items: [] });
			return;
		}
		const env = getBdEnv()!;
		const out = await runGuarded(() =>
			cached(`categories:${env.siteId}`, ["bd:catalog"], () =>
				bd.storefront.listCategories(),
			),
		);
		res.json(out.ok ? out.data : { items: [] });
	});

	app.get("/api/bd/store/products/:id", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.status(404).json({ error: "unconfigured" });
			return;
		}
		const out = await runGuarded(() => bd.storefront.getProduct(req.params["id"]));
		if (out.ok) res.json(out.data);
		else res.status(out.suspended ? 503 : 404).json({ error: out.reason });
	});

	// Approved reviews + aggregate (avgRating, totalCount) for one product.
	app.get("/api/bd/store/products/:id/reviews", async (req, res) => {
		const bd = getBd();
		const empty = { items: [], nextCursor: null, avgRating: 0, totalCount: 0 };
		if (!bd) {
			res.json(empty);
			return;
		}
		const limit = req.query["limit"] ? Number(req.query["limit"]) : 20;
		const out = await runGuarded(() =>
			bd.storefront.getProductReviews(req.params["id"], { limit }),
		);
		res.json(out.ok ? out.data : empty);
	});

	// "You may also like" recommendations for one product.
	app.get("/api/bd/store/products/:id/related", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.json({ items: [] });
			return;
		}
		const limit = req.query["limit"] ? Number(req.query["limit"]) : 6;
		const out = await runGuarded(() =>
			bd.storefront.getRelatedProducts(req.params["id"], { limit }),
		);
		res.json(out.ok ? out.data : { items: [] });
	});

	// Companion / cross-sell addons ("complete your X") for one product.
	app.get("/api/bd/store/products/:id/addons", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.json({ items: [] });
			return;
		}
		const out = await runGuarded(() =>
			bd.storefront.getProductAddons(req.params["id"]),
		);
		res.json(out.ok ? out.data : { items: [] });
	});
	// [/bd:store]

	// [bd:subscriptions]
	// ---- Plans ------------------------------------------------------
	/** The plans page, on the way to pay the customer was looking at. */
	const plansHref = (period: unknown) =>
		period === "year" ? "/subscriptions?billing=year" : "/subscriptions";

	app.get("/api/bd/subscriptions", async (req, res) => {
		const [page, session] = await Promise.all([
			loadPlans(req.query["billing"] === "year" ? "year" : null),
			readSession(readCookie(req, SESSION_COOKIE)).catch(() => null),
		]);
		// Choosing a plan needs a signed-in customer; anyone else signs in first.
		res.json({ page, signedIn: session !== null });
	});

	// BD checks the plan and the price; no amount is taken from the browser.
	app.post("/api/bd/subscriptions/:id/checkout", async (req, res) => {
		const session = await readSession(readCookie(req, SESSION_COOKIE)).catch(() => null);
		const plans = plansHref(req.body?.period);
		const proto = (req.headers["x-forwarded-proto"] as string) || req.protocol || "http";
		const origin = `${proto}://${req.headers.host ?? "localhost"}`;
		const priceId: unknown = req.body?.priceId;
		const out = session
			? await startPlanCheckout(session.token, req.params["id"] ?? "", {
					priceId: typeof priceId === "string" ? priceId : undefined,
					successUrl: `${origin}/subscriptions?session_id={CHECKOUT_SESSION_ID}`,
					cancelUrl: `${origin}${plans}`,
				})
			: null;
		res.json(out ?? { signIn: `/my-account?next=${encodeURIComponent(plans)}` });
	});

	// ---- Members ----------------------------------------------------
	// The page's address and its content each ask first, so the content only
	// leaves the server for a customer with a plan. To ask for one plan instead
	// of any, name it in place of `null`.
	app.get("/members", async (req, res, next) => {
		const access = await customerPaywall(readCookie(req, SESSION_COOKIE), null, "/members");
		if (access.allowed) next();
		else res.redirect(access.href);
	});

	app.get("/api/bd/members", async (req, res) => {
		const access = await customerPaywall(readCookie(req, SESSION_COOKIE), null, "/members");
		res.set("Cache-Control", "private, no-store");
		res.json(access.allowed ? membersPage : { href: access.href });
	});

	app.post("/api/bd/portal/plan", async (req, res) => {
		const session = await readSession(readCookie(req, SESSION_COOKIE));
		const portal = session
			? portalForSession(session.organizationId, session.token)
			: null;
		if (!portal) {
			res.status(401).json({ error: "sign_in_required" });
			return;
		}
		const cancel = req.body?.intent === "cancel";
		const out = await runGuarded(() =>
			cancel ? portal.cancelSubscription() : portal.resumeSubscription(),
		);
		if (out.ok) {
			res.json({
				cancelAtPeriodEnd: out.data.cancelAtPeriodEnd,
				accessUntil: out.data.accessUntil,
			});
		} else {
			res.status(400).json({ error: out.reason });
		}
	});
	// [/bd:subscriptions]

	// [bd:store]
	// ---- Cart -------------------------------------------------------
	app.get("/api/bd/cart", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.json(null);
			return;
		}
		const token = readCookie(req, VISITOR_COOKIE);
		if (!token) {
			res.json(null); // no cart yet — nothing minted
			return;
		}
		const out = await runGuarded(() => bd.cart.forVisitor(token).get());
		res.json(out.ok ? out.data : null);
	});

	// Add to the cart for <bd-product>: JSON { productId, variantId?, quantity?,
	// options? } in; { ok, itemCount } or { ok: false, error } out. The first
	// add mints the visitor's cart cookie.
	app.post("/api/bd/cart/add", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.status(503).json({ ok: false, error: "The store isn't connected yet." });
			return;
		}
		if (!req.is("application/json")) {
			res.status(415).json({ ok: false, error: "Send JSON." });
			return;
		}
		const body = (req.body ?? {}) as { productId?: unknown; variantId?: unknown; quantity?: unknown; options?: unknown };
		const productId = typeof body.productId === "string" ? body.productId : "";
		if (!productId) {
			res.status(400).json({ ok: false, error: "Choose a product." });
			return;
		}
		const quantity = Math.max(1, Math.min(99, Math.floor(Number(body.quantity) || 1)));
		const options =
			body.options && typeof body.options === "object"
				? Object.fromEntries(
						Object.entries(body.options as Record<string, unknown>).filter(
							(entry): entry is [string, string] => typeof entry[1] === "string",
						),
					)
				: {};
		const token = ensureVisitorToken(req, res);
		const out = await runGuarded(() =>
			bd.cart.forVisitor(token).addItem({
				productId,
				quantity,
				...(typeof body.variantId === "string" && body.variantId ? { variantId: body.variantId } : {}),
				...(Object.keys(options).length > 0 ? { options } : {}),
			}),
		);
		if (out.ok) res.json({ ok: true, itemCount: out.data.itemCount });
		else res.status(out.suspended ? 503 : 502).json({ ok: false, error: "Couldn't add that to your cart. Try again." });
	});

	app.post("/api/bd/cart/items", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.status(503).json({ error: "unconfigured" });
			return;
		}
		const token = ensureVisitorToken(req, res);
		const out = await runGuarded(() =>
			bd.cart.forVisitor(token).addItem({
				productId: String(req.body?.productId ?? ""),
				...(req.body?.variantId ? { variantId: String(req.body.variantId) } : {}),
				quantity: Number(req.body?.quantity ?? 1),
			}),
		);
		if (out.ok) res.json(out.data);
		else res.status(400).json({ error: out.reason });
	});

	app.patch("/api/bd/cart/items/:id", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.status(503).json({ error: "unconfigured" });
			return;
		}
		const token = ensureVisitorToken(req, res);
		const out = await runGuarded(() =>
			bd.cart
				.forVisitor(token)
				.updateItem(req.params["id"], { quantity: Number(req.body?.quantity ?? 0) }),
		);
		if (out.ok) res.json(out.data);
		else res.status(400).json({ error: out.reason });
	});

	app.delete("/api/bd/cart/items/:id", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.status(503).json({ error: "unconfigured" });
			return;
		}
		const token = ensureVisitorToken(req, res);
		const out = await runGuarded(() =>
			bd.cart.forVisitor(token).removeItem(req.params["id"]),
		);
		if (out.ok) res.json(out.data);
		else res.status(400).json({ error: out.reason });
	});

	app.post("/api/bd/cart/coupon", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.status(503).json({ error: "unconfigured" });
			return;
		}
		const token = ensureVisitorToken(req, res);
		const out = await runGuarded(() =>
			bd.cart.forVisitor(token).applyCoupon({ code: String(req.body?.code ?? "") }),
		);
		if (out.ok) res.json(out.data);
		else res.status(400).json({ error: out.reason });
	});

	app.delete("/api/bd/cart/coupon", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.status(503).json({ error: "unconfigured" });
			return;
		}
		const token = ensureVisitorToken(req, res);
		const out = await runGuarded(() => bd.cart.forVisitor(token).removeCoupon());
		if (out.ok) res.json(out.data);
		else res.status(400).json({ error: out.reason });
	});

	app.post("/api/bd/cart/clear", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.status(503).json({ error: "unconfigured" });
			return;
		}
		const token = ensureVisitorToken(req, res);
		const out = await runGuarded(() => bd.cart.forVisitor(token).clear());
		if (out.ok) res.json(out.data);
		else res.status(400).json({ error: out.reason });
	});

	// ---- Checkout ---------------------------------------------------
	app.post("/api/bd/checkout/start", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.status(503).json({ error: "unconfigured" });
			return;
		}
		const token = readCookie(req, VISITOR_COOKIE);
		if (!token) {
			res.status(400).json({ error: "empty_cart" });
			return;
		}
		const proto = (req.headers["x-forwarded-proto"] as string) || req.protocol || "http";
		const origin = `${proto}://${req.headers.host ?? "localhost"}`;
		const out = await runGuarded(() =>
			bd.checkout.forVisitor(token).start({
				successUrl: `${origin}/cart?status=success`,
				cancelUrl: `${origin}/cart?status=cancel`,
			}),
		);
		if (out.ok) res.json({ url: out.data.stripeUrl });
		else res.status(400).json({ error: out.reason });
	});
	// [/bd:store]

	// ---- Contact form -----------------------------------------------
	app.post("/api/bd/contact", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.json({ ok: true, demo: true });
			return;
		}
		const out = await runGuarded(() =>
			bd.forms.submit(
				String(req.body?.slug ?? "general-inquiry"),
				{
					name: req.body?.name,
					email: req.body?.email,
					message: req.body?.message,
				},
				{ submitterEmail: req.body?.email, submitterName: req.body?.name },
			),
		);
		if (out.ok) res.json({ ok: true });
		else res.status(400).json({ ok: false, error: out.reason });
	});

	// ---- Generic forms (drives the <bd-form> drop-in component) ---
	//
	// The <bd-form> Angular component (from @businessdash/sdk/angular) renders any
	// dashboard-built form by slug. It needs (1) the published schema to render
	// the field tree and (2) a submit endpoint. Both stay server-side so the
	// per-site API key never reaches the browser — the browser talks only to
	// these two local proxies. The component is pointed at them by the thin
	// adapter in `src/app/lib/bd-forms.client.ts`.
	app.get("/api/bd/forms/:slug/schema", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.status(404).json({ error: "not_configured" });
			return;
		}
		const slug = String(req.params["slug"]);
		const env = getBdEnv()!;
		const out = await runGuarded(() =>
			cached(`form-schema:${env.siteId}:${slug}`, ["bd:forms", `bd:forms:${slug}`], () =>
				bd.forms.schema(slug),
			),
		);
		if (out.ok) res.json(out.data);
		else res.status(400).json({ error: out.reason });
	});

	app.post("/api/bd/forms/:slug/submit", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			// Unconfigured site: confirm without storing so the demo still works.
			res.json({ ok: true, status: 200, dryRun: true });
			return;
		}
		const slug = String(req.params["slug"]);
		const body = (req.body ?? {}) as {
			data?: Record<string, unknown>;
			submitterEmail?: string;
			submitterName?: string;
			dryRun?: boolean;
			source?: string;
			referrer?: string;
			metadata?: Record<string, unknown>;
		};
		// forms.submit never throws for an expected failure — it resolves to a
		// FormSubmitResult. Pass it straight back so the component can render
		// success or the exact field-level problem inline.
		const sessionToken = readCookie(req, SESSION_COOKIE);
		const result = await bd.forms.submit(slug, body.data ?? {}, {
			// The signed-in customer, if any: rows this form adds to a table with
			// an owner policy (the todos) become theirs.
			...(sessionToken ? { sessionToken } : {}),
			...(body.submitterEmail ? { submitterEmail: body.submitterEmail } : {}),
			...(body.submitterName ? { submitterName: body.submitterName } : {}),
			...(body.dryRun ? { dryRun: true } : {}),
			...(body.source ? { source: body.source } : {}),
			...(body.referrer ? { referrer: body.referrer } : {}),
			...(body.metadata ? { metadata: body.metadata } : {}),
		});
		res.status(result.ok ? 200 : result.status || 400).json(result);
	});

	// ---- Todos (relational custom-collections demo) -----------------
	//
	// `bd.data-model.config.ts` declares `todos` plus `todoImages`, whose
	// `todo` field is a RELATION back to `todos`.
	//
	// READ: the SDK's documented custom-database read path —
	// `dataModel.listRecords({ object })` — for both collections, joined here.
	// Relations come back as LINKS (`relations.todo` on each image is
	// `[{ recordId, object }]`, not an embedded row), so the join groups
	// images by the todo record they point at.
	//
	// WRITE: POST submits the generated "Todo Form" via `bd.forms.submit` —
	// forms are the SDK's documented create path for custom collections;
	// there is no direct row-write surface.
	//
	// Both tables use row-level security: each signed-in customer reads only
	// their own todos (the read carries their session) and owns the ones the
	// form adds. Signed out → `{ signedOut: true }`.
	app.get("/api/bd/todos", async (req, res) => {
		const session = await readSession(readCookie(req, SESSION_COOKIE)).catch(() => null);
		if (!session) {
			res.json({ available: false, signedOut: true, reason: null, todos: [] });
			return;
		}
		const dataModel = getBdDataModel(session.token);
		if (!dataModel) {
			res.json({
				available: false,
				reason: "BD isn't configured — see .env.example.",
				todos: [],
			});
			return;
		}
		const asOptionalText = (value: unknown): string | null =>
			typeof value === "string" && value.length > 0 ? value : null;
		try {
			const [todosRes, imagesRes] = await Promise.all([
				dataModel.listRecords({ object: TODOS_OBJECT_ID, limit: 50 }),
				dataModel.listRecords({ object: TODO_IMAGES_OBJECT_ID, limit: 200 }),
			]);
			if (!todosRes.available || !imagesRes.available) {
				res.json({
					available: false,
					reason:
						"Custom objects aren't available on this org's plan, or the model hasn't been promoted yet.",
					todos: [],
				});
				return;
			}
			const imagesByTodo = new Map<
				string,
				Array<{ url: string; alt: string | null; label: string | null }>
			>();
			for (const record of imagesRes.records) {
				const url = record.fields["url"];
				if (typeof url !== "string" || url.length === 0) continue;
				const image = {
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
			res.json({
				available: true,
				reason: null,
				todos: todosRes.records.map((record) => ({
					id: record.id,
					title:
						typeof record.fields["title"] === "string"
							? record.fields["title"]
							: "(untitled)",
					done: record.fields["done"] === true,
					notes: asOptionalText(record.fields["notes"]),
					createdAt: String(record.createdAt),
					images: imagesByTodo.get(record.id) ?? [],
				})),
			});
		} catch (err) {
			res.json({
				available: false,
				reason: err instanceof Error ? err.message : "Couldn't read todos.",
				todos: [],
			});
		}
	});

	app.post("/api/bd/todos", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.status(503).json({
				ok: false,
				message: "BD isn't configured — see .env.example.",
			});
			return;
		}
		const title = String(req.body?.title ?? "").trim();
		const notes = String(req.body?.notes ?? "").trim();
		if (!title) {
			res.status(400).json({ ok: false, message: "Title is required." });
			return;
		}
		// Keyed by each field's output key — `validateFormSubmission` accepts
		// output keys (preferred) or legacy field ids.
		const sessionToken = readCookie(req, SESSION_COOKIE);
		const result = await bd.forms.submit(
			TODO_FORM_SLUG,
			{ title, ...(notes ? { notes } : {}) },
			// The signed-in customer owns the new todo (row-level security).
			sessionToken ? { sessionToken } : {},
		);
		if (!result.ok) {
			res.status(result.status >= 400 ? result.status : 400).json({
				ok: false,
				message:
					result.reason === "not_found"
						? 'Couldn\'t add that todo — is the generated "Todo Form" Live?'
						: result.message,
			});
			return;
		}
		res.json({ ok: true });
	});

	// ---- Reviews wall (aggregate + paginated) -----------------------
	app.get("/api/bd/reviews", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.json({ items: [], totalCount: 0, nextOffset: null });
			return;
		}
		const offset = req.query["offset"] ? Number(req.query["offset"]) : undefined;
		const limit = req.query["limit"] ? Number(req.query["limit"]) : 10;
		const env = getBdEnv()!;
		const out = await runGuarded(() =>
			cached(
				`reviews:${env.siteId}:${offset ?? 0}:${limit}`,
				["bd:reviews"],
				() => bd.reviews.list({ limit, ...(offset !== undefined ? { offset } : {}) }),
			),
		);
		res.json(out.ok ? out.data : { items: [], totalCount: 0, nextOffset: null });
	});

	// The reviews page's data: the rating with its count per star, the first
	// `shown` reviews (`?source=` for one platform), the platforms for the
	// filter, the "Show more" link, and whether a customer is signed in.
	app.get("/api/bd/reviews/page", async (req, res) => {
		const bd = getBd();
		const env = getBdEnv();
		const params = new URLSearchParams();
		for (const key of ["source", "shown"]) {
			const value = req.query[key];
			if (typeof value === "string") params.set(key, value);
		}
		const data = await loadReviewsPage({
			params,
			list:
				bd && env
					? (query) =>
							cached(
								`reviews:${env.siteId}:${query.source ?? "all"}:${query.offset ?? 0}:${query.limit}`,
								["bd:reviews"],
								() => bd.reviews.list(query),
							)
					: null,
			totals: getPageBundle().then((bundle) => bundle?.reviews),
			signedIn: readSession(readCookie(req, SESSION_COOKIE)).then((session) => session !== null),
		});
		res.set("Cache-Control", "no-store").json(data);
	});

	// { rating, title?, body } from <bd-review-writer> on /reviews, for the
	// signed-in customer. It shows once the business approves it.
	app.post("/api/bd/reviews/write", async (req, res) => {
		res.set("Cache-Control", "no-store");
		if (!getBd()) {
			res.status(503).json({ ok: false, error: "Reviews aren't connected yet." });
			return;
		}
		// A JSON body only: a form on another site can't send one.
		if (!req.is("application/json")) {
			res.status(415).json({ ok: false, error: "Send JSON." });
			return;
		}
		const session = await readSession(readCookie(req, SESSION_COOKIE)).catch(() => null);
		const portal = session ? portalForSession(session.organizationId, session.token) : null;
		if (!portal) {
			res.status(401).json({ ok: false, error: "Sign in to write a review." });
			return;
		}
		const checked = checkReview((req.body ?? {}) as Record<string, unknown>);
		if (!checked.ok) {
			res.status(400).json({ ok: false, error: checked.error });
			return;
		}
		try {
			await portal.submitReview(checked.review);
			res.json({ ok: true });
		} catch {
			res.status(502).json({ ok: false, error: "Couldn't send your review. Try again." });
		}
	});

	// [bd:booking]
	// ---- Scheduling / booking ---------------------------------------
	app.get("/api/bd/scheduling/event-types", async (_req, res) => {
		const bd = getBd();
		if (!bd) {
			res.json({ items: [] });
			return;
		}
		const env = getBdEnv()!;
		const out = await runGuarded(() =>
			cached(`sched:${env.siteId}`, ["bd:scheduling"], () =>
				bd.scheduling.listEventTypes(),
			),
		);
		res.json({ items: out.ok ? out.data : [] });
	});

	app.get("/api/bd/scheduling/:slug/slots", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.json({ slots: [] });
			return;
		}
		const fromRaw = req.query["from"] as string | undefined;
		const toRaw = req.query["to"] as string | undefined;
		const from = fromRaw ? new Date(fromRaw) : new Date();
		const to = toRaw ? new Date(toRaw) : new Date(Date.now() + 1000 * 60 * 60 * 24 * 14);
		const out = await runGuarded(() =>
			bd.scheduling.getAvailableSlots(req.params["slug"], { from, to }),
		);
		res.json({ slots: out.ok ? out.data : [] });
	});

	app.post("/api/bd/scheduling/:slug/book", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.status(503).json({ error: "unconfigured" });
			return;
		}
		const out = await runGuarded(() =>
			bd.scheduling.confirmBooking({
				eventTypeSlug: req.params["slug"],
				startAt: new Date(String(req.body?.startAt ?? "")),
				invitee: {
					email: String(req.body?.email ?? ""),
					name: String(req.body?.name ?? ""),
					phone: req.body?.phone ? String(req.body.phone) : null,
					timezone:
						String(req.body?.timezone ?? "") ||
						Intl.DateTimeFormat().resolvedOptions().timeZone,
				},
				...(req.body?.notes ? { notes: String(req.body.notes) } : {}),
			}),
		);
		if (out.ok) res.json({ ok: true, status: out.data.status, bookingId: out.data.bookingId });
		else res.status(400).json({ ok: false, error: out.reason });
	});
	// [/bd:booking]

	// ---- Customer portal --------------------------------------------
	app.get("/api/bd/portal/me", async (req, res) => {
		const session = await readSession(readCookie(req, SESSION_COOKIE));
		if (!session) {
			res.json({ signedIn: false });
			return;
		}
		const portal = portalForSession(session.organizationId, session.token);
		const work = portal
			? await runGuarded(() => portal.getWork())
			: ({ ok: false, suspended: false, reason: "unconfigured" } as const);
		let plan = null;
		// [bd:subscriptions]
		const sub = portal ? await runGuarded(() => portal.getSubscription()) : null;
		plan = sub?.ok ? sub.data.subscription : null;
		// [/bd:subscriptions]
		res.json({
			signedIn: true,
			user: session.user,
			organizationId: session.organizationId,
			role: session.role,
			work: work.ok ? work.data : null,
			plan,
		});
	});

	app.post("/api/bd/portal/review", async (req, res) => {
		const session = await readSession(readCookie(req, SESSION_COOKIE));
		if (!session) {
			res.status(401).json({ error: "sign_in_required" });
			return;
		}
		const portal = portalForSession(session.organizationId, session.token);
		if (!portal) {
			res.status(503).json({ error: "unconfigured" });
			return;
		}
		const out = await runGuarded(() =>
			portal.submitReview({
				rating: Number(req.body?.rating ?? 5),
				...(req.body?.title ? { title: String(req.body.title) } : {}),
				body: String(req.body?.body ?? ""),
				...(req.body?.jobId ? { jobId: String(req.body.jobId) } : {}),
			}),
		);
		if (out.ok) res.json({ ok: true, status: out.data.status ?? "pending" });
		else res.status(400).json({ ok: false, error: out.reason });
	});

	// ---- Parallel page render (service × area) ----------------------
	app.get("/api/bd/services/:service/:area", async (req, res) => {
		const bd = getBd();
		if (!bd) {
			res.status(404).json({ error: "unconfigured" });
			return;
		}
		const { service, area } = req.params;
		const env = getBdEnv()!;
		const out = await runGuarded(() =>
			cached(
				`pp:${env.siteId}:service-area:${service}:${area}`,
				["bd:parallel-pages"],
				() => bd.parallelPages.render("service-area", { service, area }),
			),
		);
		if (out.ok) res.json(out.data);
		else res.status(out.suspended ? 503 : 404).json({ error: out.reason });
	});

	// List the (service × area) variants for the index page.
	app.get("/api/bd/services", async (_req, res) => {
		const bd = getBd();
		if (!bd) {
			res.json({ variants: [] });
			return;
		}
		const env = getBdEnv()!;
		const out = await runGuarded(() =>
			cached(`ppv:${env.siteId}:service-area`, ["bd:parallel-pages"], () =>
				bd.parallelPages.listVariants("service-area"),
			),
		);
		res.json(out.ok ? out.data : { variants: [] });
	});

	// ---- Auth handler ------------------------------------------------
	// Behind the sign-in screen on /my-account (<bd-sign-in>): customer/*
	// (password, emailed codes) and customer/oauth/* ("Continue with Google /
	// Apple / GitHub / Discord"), WorkOS underneath through BD. It sets the
	// httpOnly session cookie; me and sign-out round it out.
	if (env) {
		const auth = createAuthHandler({
			baseUrl: env.baseUrl,
			apiKey: env.apiKey,
			// For the logo in the header (`branding`).
			siteId: env.siteId,
			...(env.authCallbackUrl ? { callbackUrl: env.authCallbackUrl } : {}),
			basePath: "/api/bd-auth",
			defaultReturnTo: "/my-account",
			signOutReturnTo: "/",
			// BD_OAUTH_PROVIDERS: the "Continue with …" buttons (google,apple,discord).
			// Unset or empty: email and password only.
			oauthProviders: env.oauthProviders ?? "",
		});
		const authBridge = (handler: (r: Request) => Promise<Response>) =>
			async (req: ExRequest, res: ExResponse) => {
				const web = await handler(nodeToWebRequest(req));
				await writeWebResponse(web, res);
			};
		app.get(/^\/api\/bd-auth(\/.*)?$/, authBridge(auth.GET));
		app.post(/^\/api\/bd-auth(\/.*)?$/, authBridge(auth.POST));
	} else {
		// Unconfigured: answer auth probes with a clear 503 instead of SSR HTML.
		app.all(/^\/api\/bd-auth(\/.*)?$/, (_req, res) => {
			res.status(503).json({ error: "auth_unconfigured" });
		});
	}

	// (The revalidate webhook is mounted at the top of this function so its
	// raw body is captured before the JSON parser runs — see above.)

	// ---- SEO proxies ------------------------------------------------
	app.get("/sitemap.xml", async (_req, res) => {
		const bd = getBd();
		const e = getBdEnv();
		if (!bd || !e) {
			res.status(200).type("application/xml").send(
				`<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9"></urlset>`,
			);
			return;
		}
		const url = `${e.baseUrl.replace(/\/$/, "")}/${bd.parallelPages.sitemapUrl()}`;
		try {
			const upstream = await fetch(url, {
				headers: { Authorization: `Bearer ${e.apiKey}` },
			});
			res.status(upstream.status)
				.type(upstream.headers.get("content-type") ?? "application/xml")
				.send(await upstream.text());
		} catch {
			res.status(502).type("application/xml").send("");
		}
	});

	app.get("/robots.txt", async (_req, res) => {
		const bd = getBd();
		const e = getBdEnv();
		if (!bd || !e) {
			res.status(200).type("text/plain").send("User-agent: *\nAllow: /\n");
			return;
		}
		const url = `${e.baseUrl.replace(/\/$/, "")}/${bd.parallelPages.robotsUrl()}`;
		try {
			const upstream = await fetch(url, {
				headers: { Authorization: `Bearer ${e.apiKey}` },
			});
			res.status(upstream.status)
				.type(upstream.headers.get("content-type") ?? "text/plain")
				.send(await upstream.text());
		} catch {
			res.status(502).type("text/plain").send("User-agent: *\nAllow: /\n");
		}
	});

	// ---- AI surfaces: llms.txt + MCP connector (SDK 0.9.53) ---------
	//
	// AEO (answer-engine optimization): `/llms.txt` serves the org-curated
	// artifact from THIS domain's root — the only place AI crawlers look for
	// it — while the source of truth stays on BD (Dashboard → Marketing →
	// AI Distribution). `/api/mcp` + `/.well-known/mcp.json` give this domain
	// the site's MCP connector: JSON-RPC proxied verbatim, with the platform
	// still enforcing the org's MCP opt-in + per-tool write gates. All three
	// take the BD app ORIGIN (host root), not the package API base. The
	// companion PRODUCT FEED needs no proxy — build its URL with
	// `productFeedUrl` from `@businessdash/sdk/distribution` and submit it to
	// merchant/feed programs. The SDK handlers are web-standard
	// `Request → Response`; we bridge to Express the same way as the auth
	// handler above.
	const aiHost = getBdHostBase();
	const aiSiteId = getBdEnv()?.siteId;
	if (aiHost && aiSiteId) {
		const aiOptions = { siteId: aiSiteId, baseUrl: aiHost };
		const llmsTxt = llmsTxtHandler(aiOptions);
		const mcp = mcpHandler(aiOptions);
		const mcpManifest = mcpManifestHandler(aiOptions);

		app.get("/llms.txt", async (_req, res) => {
			await writeWebResponse(await llmsTxt(), res);
		});
		app.post("/api/mcp", async (req, res) => {
			await writeWebResponse(await mcp.POST(nodeToWebRequest(req)), res);
		});
		app.get("/api/mcp", async (_req, res) => {
			await writeWebResponse(await mcp.GET(), res);
		});
		app.get("/.well-known/mcp.json", async (req, res) => {
			await writeWebResponse(await mcpManifest(nodeToWebRequest(req)), res);
		});
	} else {
		app.get("/llms.txt", (_req, res) => {
			res.status(404).type("text/plain").send("llms.txt is not configured.\n");
		});
		app.all(["/api/mcp", "/.well-known/mcp.json"], (_req, res) => {
			res.status(503).json({ error: "MCP is not configured." });
		});
	}
}

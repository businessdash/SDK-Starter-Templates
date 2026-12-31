import {
	BdPaymentLapsedError,
	BdServiceSuspendedError,
	type BdClient,
	createAuthHandler,
	createBdClient,
	createBdApiClient,
	getTenantSession,
} from "@businessdash/sdk";
import { createGenericRevalidateHandler } from "@businessdash/sdk/adapters/revalidate";
import { blocked, type PaywallAccess } from "@businessdash/sdk/paywall"; // [bd-line:subscriptions]

import { invalidateTags } from "./cache";

/**
 * Server-side BD client. HTMX renders are entirely server-side
 * — the browser only receives HTML, never the SDK or the bearer
 * key. One client instance is reused across requests.
 *
 * Returns `null` when env isn't configured so section endpoints
 * can render local fallbacks (no crash, no blank page).
 */

const apiKey = process.env["BD_API_KEY"];
// This starter is server-rendered (no client bundle), so it reads plain env
// vars directly — there's no public/private split to consolidate here.
const siteId = process.env["BD_SITE_ID"];
const rawBaseUrl = process.env["BD_PACKAGE_API_BASE_URL"];
// Only for the older hosted sign-in page; the sign-in screen doesn't need it.
const callbackUrl = process.env["BD_AUTH_CALLBACK_URL"];
const revalidationSecret = process.env["BD_REVALIDATION_SECRET"];

function normaliseBaseUrl(input: string): string {
	const next = input.trim().replace(/\/$/, "");
	if (next.endsWith("/api/package/v1")) return next;
	return `${next}/api/package/v1`;
}

/** Host root (e.g. https://businessdash.us) — sitemap/robots live here. */
export const hostBase = rawBaseUrl ? rawBaseUrl.trim().replace(/\/+$/, "") : null;
/** Package API base (…/api/package/v1). */
export const packageBase = rawBaseUrl ? normaliseBaseUrl(rawBaseUrl) : null;
export const SITE_ID = siteId ?? null;
export const API_KEY = apiKey ?? null;

/** True once the site is wired to BD (site id resolved). Drives the
 *  dismissable "not connected" setup banner in the page shell. */
export const BD_CONFIGURED = Boolean(siteId);
/** Host root for dashboard links (falls back to production). */
export const BD_HOST = hostBase ?? "https://businessdash.us";

let cached: BdClient | null | undefined;

export function getBd(): BdClient | null {
	if (cached !== undefined) return cached;
	if (!apiKey || !siteId || !packageBase) {
		cached = null;
		return cached;
	}
	cached = createBdClient({ apiKey, siteId, baseUrl: packageBase });
	return cached;
}

/**
 * What the page's analytics script gets. Its key is the publishable token
 * (`BD_PK`, `pk_…`), the one key made for browsers; the secret BD_API_KEY
 * never leaves this server. No token: analytics stays off.
 */
export const ANALYTICS_PUBLIC = {
	siteId: siteId ?? null,
	baseUrl: packageBase,
	apiKey: process.env["BD_PK"] || null,
};

/**
 * Custom-database reader for the Todos demo — the SDK's documented READ path
 * for custom collections is `createBdApiClient(...).site(id).dataModel`
 * (`listRecords({ object })`). Needs `metadata:read_records` on the key;
 * null when env isn't configured. Reads AS the signed-in customer
 * (`withSession`), so tables with row-level security (the todos) return only
 * that customer's own rows.
 */
export function getBdDataModel(sessionToken: string) {
	if (!apiKey || !siteId || !packageBase) return null;
	return createBdApiClient({ apiKey, baseUrl: packageBase })
		.site(siteId)
		.dataModel.withSession(sessionToken);
}

/** True when a thrown SDK error means the org's site is suspended. */
export function isUnavailable(err: unknown): boolean {
	return err instanceof BdServiceSuspendedError || err instanceof BdPaymentLapsedError;
}

// ── auth + portal ──────────────────────────────────────────────────

/**
 * Behind the sign-in screen on /my-account: customer/* (password, emailed
 * codes) and customer/oauth/* ("Continue with Google / Apple / GitHub /
 * Discord"), WorkOS underneath through BD. Sets the httpOnly session cookie;
 * me and sign-out round it out. Null when not configured.
 */
export const authHandler =
	apiKey && packageBase
		? createAuthHandler({
				baseUrl: packageBase,
				apiKey,
				// For the logo in the header (`branding`).
				siteId,
				...(callbackUrl ? { callbackUrl } : {}),
				defaultReturnTo: "/my-account",
				signOutReturnTo: "/",
				// BD_OAUTH_PROVIDERS: the "Continue with …" buttons (google,apple,discord).
				// Unset or empty: email and password only.
				oauthProviders: process.env["BD_OAUTH_PROVIDERS"] ?? "",
			})
		: null;

export type CustomerSession = {
	token: string;
	organizationId: string;
	user: { id: string; email: string | null; firstName: string | null; lastName: string | null };
	role: string | null;
};

/** Validate the `bd_session` cookie value against BD. */
export async function getSession(cookieValue: string | null): Promise<CustomerSession | null> {
	if (!apiKey || !packageBase || !cookieValue) return null;
	try {
		const s = await getTenantSession({ cookieValue, baseUrl: packageBase, apiKey });
		if (!s) return null;
		return { token: cookieValue, organizationId: s.organizationId, user: s.user, role: s.role };
	} catch {
		return null;
	}
}

/** Session-scoped customer-portal client. */
export function portalFor(session: CustomerSession) {
	const client = createBdApiClient({ apiKey: apiKey as string, baseUrl: packageBase as string });
	return client.customerPortal(session.organizationId).withSession(session.token);
}

// [bd:subscriptions]
/**
 * Whether this visitor may see something kept for paying customers: a plan's
 * key or an unlock's name, or `null` for any plan. If not, `href` is where to
 * send them: to sign in and back to `returnTo`, or to the plans. A yes is kept
 * for five minutes; a no is asked again every time.
 */
export async function checkPaywall(
	cookieValue: string | null,
	name: string | null,
	returnTo: string,
): Promise<PaywallAccess> {
	if (!apiKey || !packageBase) return blocked("sign_in", { returnTo });
	return createBdApiClient({ apiKey, baseUrl: packageBase }).paywall(name, cookieValue ?? "", { returnTo });
}

/** The page where the signed-in customer pays for one of a plan's prices. */
export async function startPlanCheckout(
	session: CustomerSession,
	planId: string,
	options: { priceId: string; successUrl: string; cancelUrl: string },
): Promise<string> {
	const client = createBdApiClient({ apiKey: apiKey as string, baseUrl: packageBase as string });
	const { stripeUrl } = await client.subscriptions.withSession(session.token).startCheckout(planId, options);
	return stripeUrl;
}
// [/bd:subscriptions]

// ── revalidation webhook ───────────────────────────────────────────

/** HMAC-verified publish webhook → busts the in-memory tag cache. */
export const revalidateHandler = revalidationSecret
	? createGenericRevalidateHandler({
			secret: revalidationSecret,
			onTagsRevalidated: (tags) => {
				const n = invalidateTags(tags);
				console.log(`[bd] revalidate: evicted ${n} cache entr${n === 1 ? "y" : "ies"} for`, tags);
			},
		})
	: null;

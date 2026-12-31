import type { H3Event } from "h3";
import { createBdApiClient, getTenantSession } from "@businessdash/sdk";
import type {
	CustomerReviewSubmitInput,
	CustomerReviewSubmitResponse,
	CustomerWorkBundle,
} from "@businessdash/sdk/contracts";
// [bd:subscriptions]
import { BdApiError } from "@businessdash/sdk";
import type { CustomerSubscriptionResponse } from "@businessdash/sdk/contracts";
import { blocked, type PaywallAccess } from "@businessdash/sdk/paywall";
// [/bd:subscriptions]

/**
 * Customer-portal helpers.
 *
 * Customer identity is WorkOS-backed BD auth: the `/api/bd-auth/*`
 * handler mints a `bd_session` httpOnly cookie, and portal calls run
 * as `customerPortal(org).withSession(token)`. There is no user-bound
 * API key — the site key + the session token are the whole auth
 * surface, and the org is read from the validated session. Server-only.
 */

const SESSION_COOKIE = "bd_session";

export type CustomerSession = {
	/** Raw `bd_session` cookie value — the portal session token. */
	token: string;
	organizationId: string;
	user: {
		id: string;
		email: string | null;
		firstName: string | null;
		lastName: string | null;
	};
	role: string | null;
};

/** True when BD customer auth can run (API key + base URL set). */
export function isCustomerPortalConfigured(): boolean {
	return getBdBaseConfig() !== null;
}

/** Read + validate the current customer session from the `bd_session` cookie. */
export async function getCustomerSession(
	event: H3Event,
): Promise<CustomerSession | null> {
	const cfg = getBdBaseConfig();
	if (!cfg) return null;
	const token = getCookie(event, SESSION_COOKIE) ?? null;
	if (!token) return null;
	const session = await getTenantSession({
		cookieValue: token,
		baseUrl: cfg.baseUrl,
		apiKey: cfg.apiKey,
	});
	if (!session) return null;
	return {
		token,
		organizationId: session.organizationId,
		user: session.user,
		role: session.role,
	};
}

/** Build a session-scoped customer-portal client for a validated session. */
function portalFor(session: CustomerSession) {
	const cfg = getBdBaseConfig();
	if (!cfg) throw new Error("Customer portal is not configured.");
	const client = createBdApiClient({
		apiKey: cfg.apiKey,
		baseUrl: cfg.baseUrl,
	});
	return client
		.customerPortal(session.organizationId)
		.withSession(session.token);
}

/**
 * Current customer's work bundle (jobs / quotes / invoices). Returns
 * `null` when signed out; `bundle.unlinked` is true when the account
 * isn't yet tied to any of the org's customer records.
 */
export async function getCustomerWork(
	event: H3Event,
): Promise<CustomerWorkBundle | null> {
	const session = await getCustomerSession(event);
	if (!session) return null;
	return portalFor(session).getWork();
}

/**
 * Submit a review as the signed-in customer (optionally tied to one of
 * their jobs). Lands as `status: 'pending'` until staff moderates.
 * Throws when the customer isn't signed in.
 */
export async function submitCustomerReview(
	event: H3Event,
	input: CustomerReviewSubmitInput,
): Promise<CustomerReviewSubmitResponse> {
	const session = await getCustomerSession(event);
	if (!session) throw new Error("Not signed in.");
	return portalFor(session).submitReview(input);
}

// [bd:subscriptions]
/**
 * Whether the signed-in customer has a plan or unlock, and where to send them
 * if not. `null` is any plan; otherwise name one ("pro").
 *
 * A yes is remembered for five minutes and a no never is, so someone who has
 * just paid gets in on the next page.
 */
export async function customerPaywall(
	event: H3Event,
	name: string | null,
	returnTo: string,
): Promise<PaywallAccess> {
	const cfg = getBdBaseConfig();
	if (!cfg) return blocked("unavailable");
	return createBdApiClient({
		apiKey: cfg.apiKey,
		baseUrl: cfg.baseUrl,
	}).paywall(name, getCookie(event, SESSION_COOKIE), { returnTo });
}

/**
 * Start a Stripe checkout for one of a plan's prices, for the signed-in
 * customer. Returns null when nobody is signed in: a plan belongs to a person,
 * and BD refuses a plan checkout without the customer's session.
 */
export async function startPlanCheckout(
	event: H3Event,
	planId: string,
	input: { priceId?: string; successUrl: string; cancelUrl: string },
): Promise<{ url: string } | null> {
	const session = await getCustomerSession(event);
	const cfg = getBdBaseConfig();
	if (!session || !cfg) return null;
	const client = createBdApiClient({
		apiKey: cfg.apiKey,
		baseUrl: cfg.baseUrl,
	});
	try {
		const res = await client.subscriptions
			.withSession(session.token)
			.startCheckout(planId, input);
		return { url: res.stripeUrl };
	} catch (err) {
		// The session ended in the meantime.
		if (err instanceof BdApiError && err.status === 401) return null;
		throw err;
	}
}

/** Why the checkout didn't open, in words for the customer. */
export function planCheckoutProblem(err: unknown): string {
	return err instanceof BdApiError && err.code === "already_subscribed"
		? err.message
		: "We couldn't open the checkout. Please try again in a minute.";
}

/** The signed-in customer's plan with this business, and what it offers. */
export async function getCustomerSubscription(
	event: H3Event,
): Promise<CustomerSubscriptionResponse | null> {
	const session = await getCustomerSession(event);
	if (!session) return null;
	try {
		return await portalFor(session).getSubscription();
	} catch {
		return null;
	}
}

/**
 * Cancel the plan at the end of the paid period, or take a pending cancel
 * back. Access runs until `accessUntil` either way.
 */
export async function setPlanCancelled(event: H3Event, cancel: boolean) {
	const session = await getCustomerSession(event);
	if (!session) throw new Error("Not signed in.");
	const portal = portalFor(session);
	return cancel ? portal.cancelSubscription() : portal.resumeSubscription();
}
// [/bd:subscriptions]

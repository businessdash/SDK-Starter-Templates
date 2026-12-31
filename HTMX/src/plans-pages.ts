// [bd-file:subscriptions]
/** The plans page, its checkout, and /members, a page for customers with a plan. */
import { planPage } from "@businessdash/sdk/plans";

import { checkPaywall, getBd, getSession, startPlanCheckout } from "./bd";
import { html, type Raw } from "./html";
import { getCookie, page, SESSION_COOKIE } from "./layout";
import { billingSwitch, planCard, planComparison } from "./sections/plans";
import { STORE_NAV_MODULES, storeNav } from "./store-nav";

const errorNote = (text: string) => html`<p class="bd-plans__note bd-plans__note--error" role="alert">${text}</p>`;

/** `?billing=year` shows yearly prices. */
export async function subscriptionsPage(url: URL, visitorToken: string | null): Promise<string> {
	const bd = getBd();
	const params = url.searchParams;
	let body: Raw;
	try {
		// Without keys, or before a plan is published, planPage gives sample plans.
		const items = bd ? (await bd.subscriptions.listPlans()).items : [];
		const plans = planPage(items, { period: params.get("billing"), locale: "en-US" });
		body = html`${billingSwitch(plans)}
			${plans.isSample ? html`<p class="bd-plans__note">These are sample plans. Publish yours in Business Dash under Store, then Plans, and they appear here.</p>` : ""}
			<div class="bd-plans__grid">${plans.plans.map((plan) => planCard(plans, plan))}</div>
			${planComparison(plans)}`;
	} catch {
		body = errorNote("We couldn't load the plans just now. Please try again in a minute.");
	}
	return page({
		origin: url.origin,
		title: "Plans",
		description: "Our plans and what each one includes.",
		styles: ["/bd-plans.css"],
		modules: STORE_NAV_MODULES,
		subnav: await storeNav(visitorToken),
		body: html`<header class="page__head">
				<h1 class="page__title">Plans</h1>
				<p class="page__sub">Pick the plan that suits you. You can cancel from your account.</p>
			</header>
			${params.has("session_id") ? html`<p class="bd-plans__note" role="status">Thank you. Your plan is in <a href="/my-account">your account</a>.</p>` : ""}
			${params.get("error") === "checkout" ? errorNote("We couldn't open the checkout. Please try again.") : ""}
			${body}`,
	});
}

const redirect = (to: string) => new Response(null, { status: 303, headers: { Location: to, "Cache-Control": "no-store" } });

/**
 * A plan's button: on to pay for that price. A plan is the customer's own, so
 * a visitor is sent to sign in and comes back to the plans.
 */
export async function choosePlan(req: Request): Promise<Response> {
	// The browser says which address the customer is on: behind a proxy, the
	// request's own URL can be the server's local one.
	const origin = req.headers.get("origin") ?? new URL(req.url).origin;
	try {
		const form = await req.formData();
		const plans = form.get("billing") === "year" ? "/subscriptions?billing=year" : "/subscriptions";
		const session = await getSession(getCookie(req, SESSION_COOKIE));
		if (!session) return redirect(`/my-account?next=${encodeURIComponent(plans)}`);
		return redirect(
			await startPlanCheckout(session, String(form.get("planId") ?? ""), {
				priceId: String(form.get("priceId") ?? ""),
				successUrl: `${origin}/subscriptions?session_id={CHECKOUT_SESSION_ID}`,
				cancelUrl: `${origin}${plans}`,
			}),
		);
	} catch {
		return redirect("/subscriptions?error=checkout");
	}
}

/**
 * A page for customers with a plan. For one plan or unlock, put its key where
 * `null` is. Everything after the check is only sent to them.
 */
export async function membersPage(req: Request): Promise<Response> {
	const access = await checkPaywall(getCookie(req, SESSION_COOKIE), null, "/members");
	if (!access.allowed) return redirect(access.href);
	const document = await page({
		origin: new URL(req.url).origin,
		title: "Members",
		body: html`<header class="page__head"><h1 class="page__title">Members</h1></header>
			<p>Thank you for being a member. Only customers with a plan can see this page.</p>
			<p>You can see or cancel your plan in <a href="/my-account">your account</a>.</p>`,
	});
	return new Response(document, {
		headers: { "Content-Type": "text/html; charset=utf-8", "Cache-Control": "private, no-store" },
	});
}

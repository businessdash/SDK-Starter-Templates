// [bd-file:subscriptions]
import { BdApiError, createBdApiClient } from "@businessdash/sdk";
import { blocked, type PaywallAccess } from "@businessdash/sdk/paywall";
import { type PlanPage, planPage } from "@businessdash/sdk/plans";
import { createServerFn, createServerOnlyFn } from "@tanstack/solid-start";
import { getCookie, getRequestUrl } from "@tanstack/solid-start/server";

import { bdRawConfig, devwarn, getBd } from "./bd";
import { customerSession } from "./bd-server-fns";

/**
 * Whether the signed-in customer has a plan or unlock, and where to send them
 * if not. `null` is any plan; otherwise name one ("pro"). Server only.
 *
 * A yes is remembered for five minutes and a no never is, so someone who has
 * just paid gets in on the next page.
 */
export const customerPaywall = createServerOnlyFn(
	async (name: string | null, returnTo: string): Promise<PaywallAccess> => {
		const cfg = bdRawConfig();
		if (!cfg) return blocked("unavailable", { returnTo });
		return createBdApiClient({
			apiKey: cfg.apiKey,
			baseUrl: cfg.baseUrl,
		}).paywall(name, getCookie("bd_session"), { returnTo });
	},
);

/** `/subscriptions`, on the way to pay the customer was looking at. */
export function plansHref(period: string | null | undefined): string {
	return period === "year" ? "/subscriptions?billing=year" : "/subscriptions";
}

/**
 * Everything the plans page shows, prices already written out. Until a plan is
 * published, or while the site has no keys, it holds made-up plans marked
 * `isSample`. `page` is null when the call failed, so an outage never shows
 * made-up prices to customers.
 */
export const getPlans = createServerFn({ method: "GET" })
	.validator((data: { billing?: "year" }) => data)
	.handler(
		async ({ data }): Promise<{ page: PlanPage | null; signedIn: boolean }> => {
			const options = { period: data.billing ?? null };
			const bd = getBd();
			if (!bd) return { page: planPage([], options), signedIn: false };
			const [page, session] = await Promise.all([
				bd.subscriptions
					.listPlans()
					.then((res) => planPage(res.items, options))
					.catch((err) => {
						devwarn("subscriptions.listPlans", err);
						return null;
					}),
				customerSession(),
			]);
			return { page, signedIn: session !== null };
		},
	);

/**
 * Hand the signed-in customer to Stripe-hosted checkout for one of a plan's
 * prices; returns the URL to send the browser to. BD checks the plan and the
 * price; no amount is taken from the browser. A plan belongs to a person, so a
 * visitor who isn't signed in gets the sign-in link instead.
 */
export const startPlanCheckout = createServerFn({ method: "POST" })
	.validator(
		(data: { planId: string; priceId: string; period?: string | null }) => data,
	)
	.handler(
		async ({
			data,
		}): Promise<
			{ ok: true; url: string } | { ok: false; error: string; signIn?: string }
		> => {
			const plans = plansHref(data.period);
			const signInFirst = {
				ok: false as const,
				error: "Please sign in first.",
				signIn: `/my-account?next=${encodeURIComponent(plans)}`,
			};
			const cfg = bdRawConfig();
			const session = await customerSession();
			if (!cfg || !session) return signInFirst;
			const { origin } = getRequestUrl({ xForwardedHost: true });
			try {
				const res = await createBdApiClient({
					apiKey: cfg.apiKey,
					baseUrl: cfg.baseUrl,
				})
					.subscriptions.withSession(session.token)
					.startCheckout(data.planId, {
						priceId: data.priceId,
						successUrl: `${origin}/subscriptions?session_id={CHECKOUT_SESSION_ID}`,
						cancelUrl: `${origin}${plans}`,
					});
				return { ok: true, url: res.stripeUrl };
			} catch (err) {
				// The session ended in the meantime.
				if (err instanceof BdApiError && err.status === 401) return signInFirst;
				return {
					ok: false,
					error:
						err instanceof BdApiError && err.code === "already_subscribed"
							? err.message
							: "We couldn't open the checkout. Please try again in a minute.",
				};
			}
		},
	);

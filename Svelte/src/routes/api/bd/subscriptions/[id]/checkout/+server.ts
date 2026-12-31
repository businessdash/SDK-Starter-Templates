// [bd-file:subscriptions]
import { planCheckoutProblem, SESSION_COOKIE, startPlanCheckout } from '#lib/server/bd-portal.ts';

import type { RequestHandler } from './$types';

/**
 * POST /api/bd/subscriptions/[id]/checkout  { priceId?, period? }
 *
 * Hand the customer to Stripe-hosted Checkout for one of the plan's prices, and
 * return the URL to send the browser to. BD checks the plan and the price; no
 * amount is taken from the browser.
 *
 * The plan is the signed-in customer's, so a visitor who isn't signed in
 * gets a 401 and the sign-in link to send them to.
 */
export const POST: RequestHandler = async ({ params, request, url, cookies }) => {
	const body = (await request.json().catch(() => null)) as {
		priceId?: unknown;
		period?: unknown;
	} | null;
	const plans =
		body?.period === 'year' ? '/store/subscriptions?billing=year' : '/store/subscriptions';
	try {
		const res = await startPlanCheckout(cookies.get(SESSION_COOKIE), params.id, {
			priceId: typeof body?.priceId === 'string' ? body.priceId : undefined,
			successUrl: `${url.origin}/store/order?session_id={CHECKOUT_SESSION_ID}`,
			cancelUrl: `${url.origin}${plans}`
		});
		if (!res) {
			return Response.json(
				{
					ok: false,
					error: 'Please sign in first.',
					signIn: `/my-account?next=${encodeURIComponent(plans)}`
				},
				{ status: 401 }
			);
		}
		return Response.json({ ok: true, url: res.url });
	} catch (err) {
		return Response.json({ ok: false, error: planCheckoutProblem(err) });
	}
};

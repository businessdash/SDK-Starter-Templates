// [bd-file:subscriptions]
/**
 * POST /api/bd/store/subscriptions/:id/checkout  { priceId?, period? }
 *
 * Hand the signed-in customer to Stripe-hosted Checkout for one of the plan's
 * prices and return the URL to send the browser to. BD checks the plan and the
 * price; no amount is taken from the browser. A plan is the customer's own, so
 * a visitor who isn't signed in gets a 401 and the sign-in link.
 */
export default defineEventHandler(
	async (
		event,
	): Promise<
		{ ok: true; url: string } | { ok: false; error: string; signIn?: string }
	> => {
		const id = getRouterParam(event, "id");
		if (!id) return { ok: false, error: "Pick a plan." };
		const body = await readBody<{ priceId?: unknown; period?: unknown } | null>(
			event,
		);
		const { origin } = getRequestURL(event);
		const plans =
			body?.period === "year" ? "/subscriptions?billing=year" : "/subscriptions";
		try {
			const res = await startPlanCheckout(event, id, {
				priceId: typeof body?.priceId === "string" ? body.priceId : undefined,
				successUrl: `${origin}/subscriptions?session_id={CHECKOUT_SESSION_ID}`,
				cancelUrl: `${origin}${plans}`,
			});
			if (!res) {
				setResponseStatus(event, 401);
				return {
					ok: false,
					error: "Please sign in first.",
					signIn: `/my-account?next=${encodeURIComponent(plans)}`,
				};
			}
			return { ok: true, url: res.url };
		} catch (err) {
			return { ok: false, error: planCheckoutProblem(err) };
		}
	},
);

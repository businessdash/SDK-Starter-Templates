// [bd-file:subscriptions]
import type { APIRoute } from "astro";

import { startPlanCheckout } from "../../../../lib/bd-portal";

export const prerender = false;

/**
 * POST /api/bd/subscriptions/checkout  (form fields `planId`, `priceId`, `billing`)
 *
 * A plain form post, answered with a redirect: to pay for that price, to
 * sign-in for a visitor who isn't signed in (and back to the plans), or back
 * to the plans with an error.
 */
export const POST: APIRoute = async ({ request, cookies, url, redirect }) => {
	const form = await request.formData();
	const plans =
		form.get("billing") === "year"
			? "/store/subscriptions?billing=year"
			: "/store/subscriptions";
	// The browser says which address the customer is on: behind a proxy, the
	// request's own URL can be the server's local one.
	const origin = request.headers.get("origin") ?? url.origin;
	try {
		const checkout = await startPlanCheckout(
			cookies,
			String(form.get("planId") ?? ""),
			{
				priceId: String(form.get("priceId") ?? ""),
				successUrl: `${origin}/store/subscriptions?session_id={CHECKOUT_SESSION_ID}`,
				cancelUrl: `${origin}${plans}`,
			},
		);
		return redirect(
			checkout?.url ?? `/my-account?next=${encodeURIComponent(plans)}`,
			303,
		);
	} catch {
		return redirect("/store/subscriptions?error=checkout", 303);
	}
};

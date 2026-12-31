// [bd-file:subscriptions]
import { planPage } from "@businessdash/sdk/plans";
import {
	Form,
	Link,
	redirect,
	useActionData,
	useLoaderData,
	useNavigation,
} from "react-router";
import type {
	ActionFunctionArgs,
	LinksFunction,
	LoaderFunctionArgs,
	MetaFunction,
} from "react-router";

import plansStyles from "~/bd-plans.css?url";
import { PlanList } from "~/components/plans/PlanList";
import { SiteHeader } from "~/components/SiteHeader";
import { StoreNav } from "~/components/StoreNav";
import { startPlanCheckout } from "~/lib/bd-portal.server";
// [bd:store]
import { getCartSnapshot } from "~/lib/bd-store.server";
// [/bd:store]
import { listStorePlans } from "~/lib/bd-store.server";

export const links: LinksFunction = () => [
	{ rel: "stylesheet", href: plansStyles },
];

export const meta: MetaFunction = () => [{ title: "Plans — Your Business" }];

export async function loader({ request }: LoaderFunctionArgs) {
	const params = new URL(request.url).searchParams;
	const plans = await listStorePlans();
	// The header's cart badge; a project without a store has no cart.
	let cartCount = 0;
	// [bd:store]
	cartCount = (await getCartSnapshot(request))?.itemCount ?? 0;
	// [/bd:store]
	return {
		// Null when the plans couldn't be read.
		page: plans
			? planPage(plans, { period: params.get("billing"), locale: "en-US" })
			: null,
		cartCount,
		// The payment page sends the customer back here with the session id.
		subscribed: params.has("session_id"),
	};
}

export async function action({ request }: ActionFunctionArgs) {
	const form = await request.formData();
	// The browser says which address the customer is on: behind a proxy, the
	// request's own URL can be the server's local one.
	const origin =
		request.headers.get("origin") ?? new URL(request.url).origin;
	const plans =
		form.get("billing") === "year"
			? "/store/subscriptions?billing=year"
			: "/store/subscriptions";
	try {
		// A plan is the signed-in customer's own; anyone else signs in first.
		const checkout = await startPlanCheckout(
			request,
			String(form.get("planId") ?? ""),
			{
				priceId: String(form.get("priceId") ?? ""),
				successUrl: `${origin}/store/subscriptions?session_id={CHECKOUT_SESSION_ID}`,
				cancelUrl: `${origin}${plans}`,
			},
		);
		return redirect(
			checkout?.url ?? `/my-account?next=${encodeURIComponent(plans)}`,
		);
	} catch {
		return { failed: true };
	}
}

/** The plans page. `?billing=year` shows yearly prices. */
export default function PlansPage() {
	const { page, cartCount, subscribed } = useLoaderData<typeof loader>();
	const failed = useActionData<typeof action>()?.failed;
	const sending = useNavigation().formMethod === "POST";
	return (
		<>
			<SiteHeader />
			<StoreNav cartCount={cartCount} />
			<main>
				<section className="section">
					<h1 className="section__title">Plans</h1>
					<p>
						Pick the plan that suits you. You can cancel from your account.
					</p>
					{subscribed ? (
						<p className="bd-plans__note" role="status">
							Thank you. Your plan is in <a href="/my-account">your account</a>.
						</p>
					) : null}
					{failed ? (
						<p className="bd-plans__note bd-plans__note--error" role="alert">
							We couldn't open the checkout. Please try again.
						</p>
					) : null}
					{!page ? (
						<p className="bd-plans__note bd-plans__note--error" role="alert">
							We couldn't load the plans just now. Please try again in a minute.
						</p>
					) : null}
					{page && page.periods.length > 0 ? (
						<nav aria-label="Billing" className="bd-plans__switch">
							{page.periods.map((period) => (
								<Link
									aria-current={period.selected ? "true" : undefined}
									key={period.id}
									preventScrollReset
									to={`/store/subscriptions?billing=${period.id}`}
								>
									{period.label}
								</Link>
							))}
						</nav>
					) : null}
					{page ? (
						<PlanList
							buy={(plan, price, label) => (
								<Form method="post">
									<input name="planId" type="hidden" value={plan.id} />
									<input name="priceId" type="hidden" value={price.id} />
									<input name="billing" type="hidden" value={page.period} />
									<button className="bd-btn" disabled={sending} type="submit">
										{label}
									</button>
								</Form>
							)}
							page={page}
						/>
					) : null}
				</section>
			</main>
		</>
	);
}

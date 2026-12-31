// [bd-file:subscriptions]
import { $, component$, useSignal } from "@builder.io/qwik";
import {
	type DocumentHead,
	Link,
	routeLoader$,
	server$,
} from "@builder.io/qwik-city";

import { PlanCard } from "../../components/bd/plans/PlanCard";
import { PlanCompare } from "../../components/bd/plans/PlanCompare";
import { Footer } from "../../components/bd/Footer";
import { SiteHeader } from "../../components/bd/SiteHeader";
import { StoreNav } from "../../components/bd/StoreNav";
import {
	getCustomerSession,
	planCheckoutProblem,
	startPlanCheckout,
} from "../../lib/bd-portal";
import { loadPlans } from "../../lib/bd-store";
// [bd:store]
import { getCartSnapshot } from "../../lib/bd-store";
// [/bd:store]

/** This page, on the way to pay the customer was looking at. */
const hrefFor = (period: string | null | undefined) =>
	period === "year" ? "/subscriptions?billing=year" : "/subscriptions";

/**
 * The plans. `?billing=year` shows yearly prices, so the switch is two links
 * and works without JavaScript.
 */
export const usePlans = routeLoader$(async ({ cookie, url }) => {
	const [page, session] = await Promise.all([
		loadPlans(url.searchParams.get("billing")),
		getCustomerSession(cookie),
	]);
	return { page, signedIn: session !== null };
});

/**
 * Hand the signed-in customer to Stripe-hosted checkout for one of the plan's
 * prices; anyone else signs in first and comes back here. BD checks the plan
 * and the price; no amount is taken from the browser.
 */
const checkout = server$(async function (
	planId: string,
	priceId: string,
	period: string | null,
) {
	const plans = hrefFor(period);
	try {
		const res = await startPlanCheckout(this.cookie, planId, {
			priceId,
			successUrl: `${this.url.origin}/store/order?session_id={CHECKOUT_SESSION_ID}`,
			cancelUrl: `${this.url.origin}${plans}`,
		});
		const signIn = `/my-account?next=${encodeURIComponent(plans)}`;
		return { ok: true as const, url: res?.url ?? signIn };
	} catch (err) {
		return { ok: false as const, error: planCheckoutProblem(err) };
	}
});

// [bd:store]
/** The store bar's cart count. */
export const useCartCount = routeLoader$(
	async ({ cookie }) => (await getCartSnapshot(cookie))?.itemCount ?? 0,
);
// [/bd:store]

export default component$(() => {
	const data = usePlans();
	// [bd:store]
	const cartCount = useCartCount();
	// [/bd:store]
	const busy = useSignal(false);
	const error = useSignal<string | null>(null);

	const page = data.value.page;
	const signIn = data.value.signedIn
		? null
		: `/my-account?next=${encodeURIComponent(hrefFor(page?.period))}`;

	const choose = $(async (planId: string, priceId: string) => {
		busy.value = true;
		error.value = null;
		const res = await checkout(
			planId,
			priceId,
			data.value.page?.period ?? null,
		).catch(() => ({
			ok: false as const,
			error: "We couldn't open the checkout. Please try again in a minute.",
		}));
		busy.value = false;
		if (res.ok) window.location.href = res.url;
		else error.value = res.error;
	});

	return (
		<>
			<SiteHeader signedIn={data.value.signedIn} />
			<StoreNav
				// [bd:store]
				cartCount={cartCount.value}
				// [/bd:store]
			/>
			<main>
				<section class="bd-section">
					<div class="bd-section__lead">
						<span class="bd-section__eyebrow">Plans</span>
						<h1 class="bd-section__title">Choose your plan</h1>
						<p class="bd-section__sub">
							You can see or cancel your plan in your account at any time.
						</p>
					</div>

					{!page ? (
						<div class="bd-empty">
							We couldn't load our plans just now. Please try again in a few
							minutes.
						</div>
					) : (
						<>
							{page.isSample ? (
								<p class="plans__note plans__note--sample">
									These are sample plans. Publish yours in Business Dash under
									Store, then Plans, and they appear here.
								</p>
							) : null}
							{page.periods.length ? (
								<nav aria-label="How often to pay" class="plans__switch">
									{page.periods.map((period) => (
										<Link
											aria-current={period.selected ? "true" : undefined}
											class={
												period.selected
													? "plans__period plans__period--on"
													: "plans__period"
											}
											href={hrefFor(period.id)}
											key={period.id}
											scroll={false}
										>
											{period.label}
										</Link>
									))}
								</nav>
							) : null}
							{error.value ? (
								<p class="plans__error" role="alert">
									{error.value}
								</p>
							) : null}
							<div class="plans">
								{page.plans.map((plan) => (
									<PlanCard
										busy={busy.value}
										isSample={page.isSample}
										key={plan.id}
										onChoose$={(priceId) => choose(plan.id, priceId)}
										plan={plan}
										signIn={signIn}
									/>
								))}
							</div>
							{page.plans.filter((plan) => plan.features.length).length > 1 ? (
								<PlanCompare plans={page.plans} rows={page.comparison} />
							) : null}
						</>
					)}
				</section>
			</main>
			<Footer />
		</>
	);
});

export const head: DocumentHead = {
	title: "Plans — Your Business",
	meta: [
		{
			name: "description",
			content: "Our plans, what each one includes and what it costs.",
		},
	],
};

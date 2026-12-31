// [bd-file:subscriptions]
import { createFileRoute, Link } from "@tanstack/solid-router";
import { createSignal, For, Show } from "solid-js";

import { PlanCard } from "../components/bd/plans/PlanCard";
import { PlanCompare } from "../components/bd/plans/PlanCompare";
import { StoreNav } from "../components/bd/StoreNav";
import { getPlans, plansHref, startPlanCheckout } from "../lib/bd-plans-fns";
// [bd:store]
import { getCartCount } from "../lib/bd-shop-fns";

// [/bd:store]

type PlansSearch = { billing?: "year"; session_id?: string };

/**
 * The plans page. `?billing=year` shows yearly prices, so the switch is two
 * links and works without JavaScript. Choosing a plan opens Stripe's checkout
 * for a signed-in customer; anyone else signs in first and comes back here.
 */
export const Route = createFileRoute("/subscriptions")({
	component: Plans,
	validateSearch: (search: Record<string, unknown>): PlansSearch => ({
		...(search.billing === "year" ? { billing: "year" as const } : {}),
		// Stripe sends the customer back with the checkout session id.
		...(typeof search.session_id === "string"
			? { session_id: search.session_id }
			: {}),
	}),
	loaderDeps: ({ search }) => ({ billing: search.billing }),
	loader: async ({ deps }) => {
		// [bd:store]
		const cartCount = getCartCount();
		// [/bd:store]
		return {
			plans: await getPlans({ data: deps }),
			// [bd:store]
			cartCount: await cartCount,
			// [/bd:store]
		};
	},
	head: () => ({ meta: [{ title: "Plans" }] }),
});

function Plans() {
	const loaded = Route.useLoaderData();
	const search = Route.useSearch();
	const page = () => loaded().plans.page;
	const [busy, setBusy] = createSignal(false);
	const [error, setError] = createSignal<string | null>(null);
	const signIn = () =>
		loaded().plans.signedIn
			? null
			: `/my-account?next=${encodeURIComponent(plansHref(page()?.period))}`;
	const canCompare = () =>
		(page()?.plans.filter((plan) => plan.features.length) ?? []).length > 1;

	async function choose(planId: string, priceId: string) {
		setBusy(true);
		setError(null);
		const res = await startPlanCheckout({
			data: { planId, priceId, period: page()?.period },
		}).catch(() => ({
			ok: false as const,
			error: "We couldn't open the checkout. Please try again in a minute.",
			signIn: undefined,
		}));
		setBusy(false);
		if (res.ok) window.location.href = res.url;
		else if (res.signIn) window.location.href = res.signIn;
		else setError(res.error);
	}

	return (
		<>
			<StoreNav
				// [bd:store]
				cartCount={loaded().cartCount}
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

					<Show when={search().session_id}>
						<p class="plans__note">
							Thank you. Your plan is in <a href="/my-account">your account</a>.
						</p>
					</Show>

					<Show
						when={page()}
						fallback={
							<div class="bd-empty">
								We couldn't load our plans just now. Please try again in a few
								minutes.
							</div>
						}
					>
						<Show when={page()?.isSample}>
							<p class="plans__note plans__note--sample">
								These are sample plans. Publish yours in Business Dash under
								Store, then Plans, and they appear here.
							</p>
						</Show>
						<Show when={page()?.periods.length}>
							<nav aria-label="How often to pay" class="plans__switch">
								<For each={page()?.periods}>
									{(period) => (
										<Link
											activeOptions={{ exact: true }}
											aria-current={period.selected ? "true" : undefined}
											class={
												period.selected
													? "plans__period plans__period--on"
													: "plans__period"
											}
											resetScroll={false}
											search={period.id === "year" ? { billing: "year" } : {}}
											to="/subscriptions"
										>
											{period.label}
										</Link>
									)}
								</For>
							</nav>
						</Show>
						<Show when={error()}>
							<p class="plans__error" role="alert">
								{error()}
							</p>
						</Show>
						<div class="plans">
							<For each={page()?.plans}>
								{(plan) => (
									<PlanCard
										busy={busy()}
										isSample={page()?.isSample ?? false}
										onChoose={(priceId) => choose(plan.id, priceId)}
										plan={plan}
										signIn={signIn()}
									/>
								)}
							</For>
						</div>
						<Show when={canCompare()}>
							<PlanCompare
								plans={page()?.plans ?? []}
								rows={page()?.comparison ?? []}
							/>
						</Show>
					</Show>
				</section>
			</main>
		</>
	);
}

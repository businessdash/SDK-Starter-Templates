<!-- [bd-file:subscriptions] -->
<script setup lang="ts">
import BdHeader from "~/components/bd/BdHeader.vue";
import BdFooter from "~/components/bd/BdFooter.vue";
import StoreNav from "~/components/bd/StoreNav.vue"; // [bd-line:store]
import PlanCard from "~/components/bd/plans/PlanCard.vue";
import PlanCompare from "~/components/bd/plans/PlanCompare.vue";
import { computed, ref } from "vue";
import type { PlansResult } from "../../server/api/bd/store/subscriptions.get";

/**
 * The plans page: every plan with every way to pay for it. `?billing=year`
 * shows yearly prices, so the switch is two links and works without
 * JavaScript. Choosing a plan asks
 * `/api/bd/store/subscriptions/:id/checkout` for a Stripe URL, for the
 * signed-in customer; a visitor signs in first and comes back here.
 */
const route = useRoute();
const billing = computed(() =>
	route.query.billing === "year" ? "year" : "month",
);
const { data } = await useFetch<PlansResult>("/api/bd/store/subscriptions", {
	query: { billing },
});
const page = computed(() => data.value?.page ?? null);
const canCompare = computed(
	() => (page.value?.plans.filter((plan) => plan.features.length) ?? []).length > 1,
);
const hrefFor = (period: string) =>
	period === "year" ? "/subscriptions?billing=year" : "/subscriptions";
const signIn = computed(() =>
	data.value?.signedIn
		? null
		: `/my-account?next=${encodeURIComponent(hrefFor(billing.value))}`,
);
const subscribed = computed(() => typeof route.query.session_id === "string");
const busy = ref(false);
const error = ref<string | null>(null);

async function choose(planId: string, priceId: string) {
	busy.value = true;
	error.value = null;
	try {
		const res = await $fetch<
			{ ok: true; url: string } | { ok: false; error: string; signIn?: string }
		>(`/api/bd/store/subscriptions/${encodeURIComponent(planId)}/checkout`, {
			method: "POST",
			body: { priceId, period: billing.value },
			ignoreResponseError: true,
		});
		if (res.ok) window.location.href = res.url;
		else if (res.signIn) window.location.href = res.signIn;
		else error.value = res.error;
	} catch {
		error.value = "We couldn't open the checkout. Please try again in a minute.";
	} finally {
		busy.value = false;
	}
}

useHead({ title: "Plans — Your Business" });
</script>

<template>
	<div>
		<BdHeader />
		<StoreNav /><!-- [bd-line:store] -->
		<main>
			<section class="bd-section">
				<div class="bd-section__lead">
					<span class="bd-section__eyebrow">Plans</span>
					<h1 class="bd-section__title">Choose your plan</h1>
					<p class="bd-section__sub">
						You can see or cancel your plan in your account at any time.
					</p>
				</div>

				<p v-if="subscribed" class="plans__note" role="status">
					Thank you. Your plan is in
					<NuxtLink to="/my-account">your account</NuxtLink>.
				</p>

				<div v-if="!page" class="bd-empty">
					We couldn't load our plans just now. Please try again in a few minutes.
				</div>
				<template v-else>
					<p v-if="page.isSample" class="plans__note plans__note--sample">
						These are sample plans. Publish yours in Business Dash under Store, then
						Plans, and they appear here.
					</p>
					<nav v-if="page.periods.length" aria-label="How often to pay" class="plans__switch">
						<NuxtLink
							v-for="period in page.periods"
							:key="period.id"
							:aria-current="period.selected ? 'true' : undefined"
							class="plans__period"
							:class="{ 'plans__period--on': period.selected }"
							:to="hrefFor(period.id)"
						>
							{{ period.label }}
						</NuxtLink>
					</nav>
					<p v-if="error" class="plans__error" role="alert">{{ error }}</p>
					<div class="plans">
						<PlanCard
							v-for="plan in page.plans"
							:key="plan.id"
							:busy="busy"
							:is-sample="page.isSample"
							:plan="plan"
							:sign-in="signIn"
							@choose="(priceId) => choose(plan.id, priceId)"
						/>
					</div>
					<PlanCompare v-if="canCompare" :page="page" />
				</template>
			</section>
		</main>
		<BdFooter />
	</div>
</template>

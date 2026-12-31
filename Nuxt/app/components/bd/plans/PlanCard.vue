<!-- [bd-file:subscriptions] -->
<script setup lang="ts">
import type { PlanView } from "@businessdash/sdk/plans";
import PlanButton from "./PlanButton.vue";

/** One plan: its price, what it includes, and a button for each way to pay. */
defineProps<{
	plan: PlanView;
	isSample: boolean;
	/** Where to sign in first; null when the customer already has. */
	signIn: string | null;
	busy: boolean;
}>();
const emit = defineEmits<{ choose: [priceId: string] }>();
</script>

<template>
	<article class="bd-card plan" :class="{ 'plan--featured': plan.isFeatured }">
		<span v-if="plan.isFeatured" class="bd-badge plan__badge">Recommended</span>
		<img v-if="plan.imageUrl" alt="" class="plan__img" :src="plan.imageUrl" />
		<h2 class="plan__name">{{ plan.name }}</h2>
		<p v-if="plan.tagline" class="plan__muted">{{ plan.tagline }}</p>
		<template v-if="plan.price">
			<p class="plan__price">
				<strong>{{ plan.price.amount }}</strong>{{ plan.price.per }}
			</p>
			<p v-if="plan.perPerson" class="plan__muted">{{ plan.perPerson }}</p>
			<p v-if="plan.price.promotion" class="plan__promotion">
				{{ plan.price.promotion }}
			</p>
			<p v-if="plan.trial" class="plan__muted">{{ plan.trial }}</p>
			<PlanButton
				:busy="busy"
				:is-sample="isSample"
				:label="`Choose ${plan.name}`"
				:sign-in="signIn"
				@choose="emit('choose', plan.price.id)"
			/>
		</template>
		<p v-if="plan.description">{{ plan.description }}</p>
		<ul v-if="plan.features.length" class="plan__features">
			<li v-for="feature in plan.features" :key="feature.text">
				{{ feature.text }}
				<span v-if="feature.comingSoon" class="plan__soon">(Coming soon)</span>
			</li>
		</ul>
		<div v-for="price in plan.otherPrices" :key="price.id" class="plan__other">
			<p>
				{{ price.label }}: <strong>{{ price.amount }}</strong>{{ price.per }}
			</p>
			<p v-if="price.promotion" class="plan__promotion">{{ price.promotion }}</p>
			<PlanButton
				:busy="busy"
				ghost
				:is-sample="isSample"
				:label="`Choose ${plan.name}, ${price.label}`"
				:sign-in="signIn"
				@choose="emit('choose', price.id)"
			/>
		</div>
	</article>
</template>

<!-- [bd-file:subscriptions] -->
<script setup lang="ts">
import type { PlanPage } from "@businessdash/sdk/plans";

/** What each plan includes, side by side. */
const { page } = defineProps<{ page: PlanPage }>();
const isSoon = (plan: PlanPage["plans"][number], text: string) =>
	plan.features.some((feature) => feature.text === text && feature.comingSoon);
</script>

<template>
	<h2 id="compare-plans" class="plans__compare-title">Compare plans</h2>
	<div aria-labelledby="compare-plans" class="plan-compare" role="region" tabindex="0">
		<table>
			<thead>
				<tr>
					<th scope="col">What's included</th>
					<th v-for="plan in page.plans" :key="plan.id" scope="col">
						{{ plan.name }}
					</th>
				</tr>
			</thead>
			<tbody>
				<tr v-for="row in page.comparison" :key="row.text">
					<th scope="row">{{ row.text }}</th>
					<td v-for="(plan, index) in page.plans" :key="plan.id">
						<span v-if="!row.included[index]" aria-label="Not included" role="img">–</span>
						<span v-else-if="isSoon(plan, row.text)" class="plan__soon">Coming soon</span>
						<span v-else aria-label="Included" class="plan-compare__yes" role="img">✓</span>
					</td>
				</tr>
			</tbody>
		</table>
	</div>
</template>

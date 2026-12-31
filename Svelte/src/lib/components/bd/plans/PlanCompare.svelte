<!-- [bd-file:subscriptions] -->
<script lang="ts">
	import type { PlanPage, PlanView } from '@businessdash/sdk/plans';

	/** What each plan includes, side by side. */
	let { page }: { page: PlanPage } = $props();

	const isSoon = (plan: PlanView, text: string) =>
		plan.features.some((feature) => feature.text === text && feature.comingSoon);
</script>

<h2 id="compare-plans">Compare plans</h2>
<!-- Wide tables scroll in here, so the page never does. -->
<!-- svelte-ignore a11y_no_noninteractive_tabindex -->
<div class="compare" role="region" aria-labelledby="compare-plans" tabindex="0">
	<table>
		<thead>
			<tr>
				<th scope="col">What's included</th>
				{#each page.plans as plan (plan.id)}<th scope="col">{plan.name}</th>{/each}
			</tr>
		</thead>
		<tbody>
			{#each page.comparison as row (row.text)}
				<tr>
					<th scope="row">{row.text}</th>
					{#each page.plans as plan, index (plan.id)}
						<td>
							{#if !row.included[index]}
								<span role="img" aria-label="Not included">–</span>
							{:else if isSoon(plan, row.text)}
								<span class="soon">Coming soon</span>
							{:else}
								<span class="yes" role="img" aria-label="Included">✓</span>
							{/if}
						</td>
					{/each}
				</tr>
			{/each}
		</tbody>
	</table>
</div>

<style>
	h2 {
		margin: 3rem 0 1rem;
		text-align: center;
		font-size: 1.4rem;
	}
	.compare {
		overflow-x: auto;
		border: 1px solid var(--border);
		border-radius: 0.75rem;
		background: var(--card);
	}
	.compare:focus-visible {
		outline: 3px solid var(--accent);
		outline-offset: 2px;
	}
	table {
		width: 100%;
		border-collapse: collapse;
	}
	th,
	td {
		min-width: 7rem;
		padding: 0.75rem 1rem;
		border-bottom: 1px solid var(--border);
		text-align: center;
	}
	tbody tr:last-child > * {
		border-bottom: 0;
	}
	thead th {
		color: var(--title);
	}
	th:first-child {
		min-width: 9rem;
		text-align: left;
		font-weight: 500;
	}
	.soon {
		color: var(--text-muted);
		font-size: 0.85rem;
	}
	.yes {
		color: var(--accent);
		font-weight: 700;
	}
</style>

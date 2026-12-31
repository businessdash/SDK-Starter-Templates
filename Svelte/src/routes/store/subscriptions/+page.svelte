<!-- [bd-file:subscriptions] -->
<script lang="ts">
	import Header from '#lib/components/bd/Header.svelte';
	import Footer from '#lib/components/bd/Footer.svelte';
	import StoreNav from '#lib/components/bd/StoreNav.svelte';
	import PlanCard from '#lib/components/bd/plans/PlanCard.svelte';
	import PlanCompare from '#lib/components/bd/plans/PlanCompare.svelte';
	import type { PageData } from './$types';

	let { data }: { data: PageData } = $props();

	let busy = $state(false);
	let error = $state<string | null>(null);

	const hrefFor = (period?: string) =>
		period === 'year' ? '/store/subscriptions?billing=year' : '/store/subscriptions';
	const signIn = $derived(
		data.signedIn ? null : `/my-account?next=${encodeURIComponent(hrefFor(data.plans?.period))}`
	);
	const canCompare = $derived(
		(data.plans?.plans.filter((plan) => plan.features.length) ?? []).length > 1
	);

	async function choose(planId: string, priceId: string) {
		busy = true;
		error = null;
		try {
			const res = await fetch(`/api/bd/subscriptions/${encodeURIComponent(planId)}/checkout`, {
				method: 'POST',
				headers: { 'Content-Type': 'application/json' },
				body: JSON.stringify({ priceId, period: data.plans?.period })
			});
			const body = (await res.json()) as
				{ ok: true; url: string } | { ok: false; error: string; signIn?: string };
			if (body.ok) window.location.href = body.url;
			else if (body.signIn) window.location.href = body.signIn;
			else error = body.error;
		} catch {
			error = "We couldn't open the checkout. Please try again in a minute.";
		} finally {
			busy = false;
		}
	}
</script>

<svelte:head><title>Plans</title></svelte:head>

<Header />
<StoreNav cartCount={data.cartCount} />

<main class="bd-section">
	<div class="bd-section__lead">
		<span class="bd-section__eyebrow">Plans</span>
		<h1 class="bd-section__title">Choose your plan</h1>
		<p class="bd-section__sub">You can see or cancel your plan in your account at any time.</p>
	</div>

	{#if !data.plans}
		<div class="bd-empty">
			We couldn't load our plans just now. Please try again in a few minutes.
		</div>
	{:else}
		{#if data.plans.isSample}
			<p class="sample">
				These are sample plans. Publish yours in Business Dash under Store, then Plans, and they
				appear here.
			</p>
		{/if}
		{#if data.plans.periods.length}
			<nav class="switch" aria-label="How often to pay">
				{#each data.plans.periods as period (period.id)}
					<a
						class={['plans__period', period.selected && 'plans__period--on']}
						href={hrefFor(period.id)}
						aria-current={period.selected ? 'true' : undefined}
						data-sveltekit-noscroll
						data-sveltekit-keepfocus>{period.label}</a
					>
				{/each}
			</nav>
		{/if}
		{#if error}
			<p class="error" role="alert">{error}</p>
		{/if}
		<div class="plans">
			{#each data.plans.plans as plan (plan.id)}
				<PlanCard
					{plan}
					isSample={data.plans.isSample}
					{signIn}
					{busy}
					onchoose={(priceId) => choose(plan.id, priceId)}
				/>
			{/each}
		</div>
		{#if canCompare}
			<PlanCompare page={data.plans} />
		{/if}
	{/if}
</main>

<Footer />

<style>
	.sample,
	.error {
		max-width: 44rem;
		margin: 0 auto 2rem;
		padding: 0.75rem 1rem;
		border-radius: 0.75rem;
	}
	.sample {
		border: 1px dashed var(--border-strong);
		color: var(--text-muted);
		text-align: center;
	}
	.error {
		background: var(--danger-bg);
		color: var(--danger);
	}
	.switch {
		display: flex;
		width: fit-content;
		margin: 0 auto 2rem;
		padding: 0.25rem;
		border: 1px solid var(--border-strong);
		border-radius: 9999px;
	}
	.plans__period {
		display: inline-flex;
		align-items: center;
		justify-content: center;
		min-width: 6.5rem;
		min-height: 2.75rem;
		padding: 0 1.25rem;
		border: 0;
		border-radius: 9999px;
		color: var(--text);
		font-weight: 600;
	}
	.plans__period--on {
		background: var(--accent-bg);
		color: var(--accent);
	}
	.plans__period:focus-visible {
		outline: 3px solid var(--accent);
		outline-offset: 2px;
	}
	.plans {
		display: grid;
		grid-template-columns: repeat(auto-fit, minmax(min(100%, 17rem), 22rem));
		justify-content: center;
		gap: 1.25rem;
	}
</style>

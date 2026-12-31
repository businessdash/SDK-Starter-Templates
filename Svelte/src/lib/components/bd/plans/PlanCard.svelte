<!-- [bd-file:subscriptions] -->
<script lang="ts">
	import type { PlanPriceView, PlanView } from '@businessdash/sdk/plans';

	/** One plan: its price, what it includes, and a button for each way to pay. */
	let {
		plan,
		isSample,
		signIn,
		busy,
		onchoose
	}: {
		plan: PlanView;
		isSample: boolean;
		/** Where to sign in first; null when the customer already has. */
		signIn: string | null;
		busy: boolean;
		onchoose: (priceId: string) => void;
	} = $props();
</script>

{#snippet buy(price: PlanPriceView, label: string, ghost: boolean)}
	{#if isSample}
		<!-- Made up, so there's nothing to buy. -->
		<button class="bd-btn bd-btn--ghost" type="button" disabled>Sample</button>
	{:else if signIn}
		<a class={['bd-btn', ghost && 'bd-btn--ghost']} href={signIn}>{label}</a>
	{:else}
		<button
			class={['bd-btn', ghost && 'bd-btn--ghost']}
			type="button"
			disabled={busy}
			onclick={() => onchoose(price.id)}>{label}</button
		>
	{/if}
{/snippet}

<article class={['bd-card plan', plan.isFeatured && 'plan--featured']}>
	{#if plan.isFeatured}<span class="bd-badge badge">Recommended</span>{/if}
	{#if plan.imageUrl}<img src={plan.imageUrl} alt="" loading="lazy" />{/if}
	<h2>{plan.name}</h2>
	{#if plan.tagline}<p class="muted">{plan.tagline}</p>{/if}
	{#if plan.price}
		<p class="price"><strong>{plan.price.amount}</strong>{plan.price.per}</p>
		{#if plan.perPerson}<p class="muted">{plan.perPerson}</p>{/if}
		{#if plan.price.promotion}<p class="promotion">{plan.price.promotion}</p>{/if}
		{#if plan.trial}<p class="muted">{plan.trial}</p>{/if}
		{@render buy(plan.price, `Choose ${plan.name}`, false)}
	{/if}
	{#if plan.description}<p>{plan.description}</p>{/if}
	{#if plan.features.length}
		<ul>
			{#each plan.features as feature (feature.text)}
				<li>
					{feature.text}
					{#if feature.comingSoon}<span class="soon">(Coming soon)</span>{/if}
				</li>
			{/each}
		</ul>
	{/if}
	{#each plan.otherPrices as price (price.id)}
		<div class="other">
			<p>{price.label}: <strong>{price.amount}</strong>{price.per}</p>
			{#if price.promotion}<p class="promotion">{price.promotion}</p>{/if}
			{@render buy(price, `Choose ${plan.name}, ${price.label}`, true)}
		</div>
	{/each}
</article>

<style>
	.plan {
		display: flex;
		flex-direction: column;
		gap: 0.75rem;
		min-width: 0;
		padding: 1.5rem;
		overflow-wrap: anywhere;
	}
	.plan--featured {
		border-color: var(--accent);
	}
	.badge {
		align-self: flex-start;
	}
	img {
		width: 100%;
		aspect-ratio: 16 / 9;
		object-fit: cover;
		border-radius: 0.6rem;
	}
	h2 {
		font-size: 1.25rem;
	}
	.muted {
		color: var(--text-muted);
		font-size: 0.92rem;
	}
	.price {
		color: var(--text-muted);
	}
	.price strong {
		color: var(--title);
		font-size: 1.9rem;
		line-height: 1.1;
	}
	.promotion {
		color: var(--success);
		font-size: 0.92rem;
		font-weight: 600;
	}
	.bd-btn {
		min-height: 2.75rem;
		text-align: center;
	}
	.bd-btn:focus-visible {
		outline: 3px solid var(--accent);
		outline-offset: 2px;
	}
	ul {
		display: grid;
		gap: 0.5rem;
		margin: 0;
		padding: 0;
		list-style: none;
	}
	li {
		position: relative;
		padding-left: 1.5rem;
	}
	li::before {
		content: '✓';
		position: absolute;
		left: 0;
		color: var(--accent);
		font-weight: 700;
	}
	/* The tick is decoration, so screen readers skip it. */
	@supports (content: '✓' / '') {
		li::before {
			content: '✓' / '';
		}
	}
	.soon {
		color: var(--text-muted);
		font-size: 0.85rem;
	}
	/* Ways to pay that the switch doesn't reach, such as lifetime. */
	.other {
		display: grid;
		gap: 0.6rem;
		margin-top: auto;
		padding-top: 1rem;
		border-top: 1px solid var(--border);
	}
</style>

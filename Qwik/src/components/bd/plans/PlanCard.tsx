// [bd-file:subscriptions]
import { component$, type QRL } from "@builder.io/qwik";
import type { PlanPriceView, PlanView } from "@businessdash/sdk/plans";

type Buying = {
	isSample: boolean;
	/** Where to sign in first; null when the customer already has. */
	signIn: string | null;
	busy: boolean;
	onChoose$: QRL<(priceId: string) => void>;
};

/** One plan: its price, what it includes, and a button for each way to pay. */
export const PlanCard = component$<Buying & { plan: PlanView }>(
	({ plan, isSample, signIn, busy, onChoose$ }) => {
		const buying = { isSample, signIn, busy, onChoose$ };
		return (
			<article
				class={
					plan.isFeatured ? "bd-card plan plan--featured" : "bd-card plan"
				}
			>
				{plan.isFeatured ? (
					<span class="bd-badge plan__badge">Recommended</span>
				) : null}
				{plan.imageUrl ? (
					<img
						alt=""
						class="plan__img"
						height={675}
						loading="lazy"
						src={plan.imageUrl}
						width={1200}
					/>
				) : null}
				<h2 class="plan__name">{plan.name}</h2>
				{plan.tagline ? <p class="plan__muted">{plan.tagline}</p> : null}
				{plan.price ? (
					<>
						<p class="plan__price">
							<strong>{plan.price.amount}</strong>
							{plan.price.per}
						</p>
						{plan.perPerson ? (
							<p class="plan__muted">{plan.perPerson}</p>
						) : null}
						{plan.price.promotion ? (
							<p class="plan__promotion">{plan.price.promotion}</p>
						) : null}
						{plan.trial ? <p class="plan__muted">{plan.trial}</p> : null}
						<PlanButton
							{...buying}
							label={`Choose ${plan.name}`}
							price={plan.price}
						/>
					</>
				) : null}
				{plan.description ? <p>{plan.description}</p> : null}
				{plan.features.length ? (
					<ul class="plan__features">
						{plan.features.map((feature) => (
							<li key={feature.text}>
								{feature.text}
								{feature.comingSoon ? (
									<span class="plan__soon"> (Coming soon)</span>
								) : null}
							</li>
						))}
					</ul>
				) : null}
				{plan.otherPrices.map((price) => (
					<div class="plan__other" key={price.id}>
						<p>
							{price.label}: <strong>{price.amount}</strong>
							{price.per}
						</p>
						{price.promotion ? (
							<p class="plan__promotion">{price.promotion}</p>
						) : null}
						<PlanButton
							{...buying}
							ghost
							label={`Choose ${plan.name}, ${price.label}`}
							price={price}
						/>
					</div>
				))}
			</article>
		);
	},
);

const PlanButton = component$<
	Buying & { price: PlanPriceView; label: string; ghost?: boolean }
>(({ price, label, ghost, isSample, signIn, busy, onChoose$ }) => {
	const style = ghost ? "bd-btn bd-btn--ghost" : "bd-btn";
	if (isSample) {
		// Made up, so there's nothing to buy.
		return (
			<button class="bd-btn bd-btn--ghost" disabled type="button">
				Sample
			</button>
		);
	}
	if (signIn) {
		return (
			<a class={style} href={signIn}>
				{label}
			</a>
		);
	}
	return (
		<button
			class={style}
			disabled={busy}
			onClick$={() => onChoose$(price.id)}
			type="button"
		>
			{label}
		</button>
	);
});

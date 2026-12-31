// [bd-file:subscriptions]
import type { PlanPriceView, PlanView } from "@businessdash/sdk/plans";
import { For, Show } from "solid-js";

type Buying = {
	isSample: boolean;
	/** Where to sign in first; null when the customer already has. */
	signIn: string | null;
	busy: boolean;
	onChoose: (priceId: string) => void;
};

/** One plan: its price, what it includes, and a button for each way to pay. */
export function PlanCard(props: Buying & { plan: PlanView }) {
	return (
		<article
			class={
				props.plan.isFeatured ? "bd-card plan plan--featured" : "bd-card plan"
			}
		>
			<Show when={props.plan.isFeatured}>
				<span class="bd-badge plan__badge">Recommended</span>
			</Show>
			<Show when={props.plan.imageUrl}>
				<img
					alt=""
					class="plan__img"
					loading="lazy"
					src={props.plan.imageUrl ?? ""}
				/>
			</Show>
			<h2 class="plan__name">{props.plan.name}</h2>
			<Show when={props.plan.tagline}>
				<p class="plan__muted">{props.plan.tagline}</p>
			</Show>
			<Show when={props.plan.price}>
				{(price) => (
					<>
						<p class="plan__price">
							<strong>{price().amount}</strong>
							{price().per}
						</p>
						<Show when={props.plan.perPerson}>
							<p class="plan__muted">{props.plan.perPerson}</p>
						</Show>
						<Show when={price().promotion}>
							<p class="plan__promotion">{price().promotion}</p>
						</Show>
						<Show when={props.plan.trial}>
							<p class="plan__muted">{props.plan.trial}</p>
						</Show>
						<PlanButton
							busy={props.busy}
							isSample={props.isSample}
							label={`Choose ${props.plan.name}`}
							onChoose={props.onChoose}
							price={price()}
							signIn={props.signIn}
						/>
					</>
				)}
			</Show>
			<Show when={props.plan.description}>
				<p>{props.plan.description}</p>
			</Show>
			<Show when={props.plan.features.length}>
				<ul class="plan__features">
					<For each={props.plan.features}>
						{(feature) => (
							<li>
								{feature.text}
								<Show when={feature.comingSoon}>
									{" "}
									<span class="plan__soon">(Coming soon)</span>
								</Show>
							</li>
						)}
					</For>
				</ul>
			</Show>
			<For each={props.plan.otherPrices}>
				{(price) => (
					<div class="plan__other">
						<p>
							{price.label}: <strong>{price.amount}</strong>
							{price.per}
						</p>
						<Show when={price.promotion}>
							<p class="plan__promotion">{price.promotion}</p>
						</Show>
						<PlanButton
							busy={props.busy}
							ghost
							isSample={props.isSample}
							label={`Choose ${props.plan.name}, ${price.label}`}
							onChoose={props.onChoose}
							price={price}
							signIn={props.signIn}
						/>
					</div>
				)}
			</For>
		</article>
	);
}

function PlanButton(
	props: Buying & { price: PlanPriceView; label: string; ghost?: boolean },
) {
	const style = () => (props.ghost ? "bd-btn bd-btn--ghost" : "bd-btn");
	return (
		<Show
			when={!props.isSample}
			fallback={
				// Made up, so there's nothing to buy.
				<button class="bd-btn bd-btn--ghost" disabled type="button">
					Sample
				</button>
			}
		>
			<Show
				when={props.signIn}
				fallback={
					<button
						class={style()}
						disabled={props.busy}
						onClick={() => props.onChoose(props.price.id)}
						type="button"
					>
						{props.label}
					</button>
				}
			>
				<a class={style()} href={props.signIn ?? ""}>
					{props.label}
				</a>
			</Show>
		</Show>
	);
}

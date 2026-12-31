// [bd-file:subscriptions]
import type {
	PlanPage,
	PlanPriceView,
	PlanView,
} from "@businessdash/sdk/plans";
import type { ReactNode } from "react";

type BuyButton = (
	plan: PlanView,
	price: PlanPriceView,
	/** "Choose Pro", or "Choose Lifetime" for another way to pay for it. */
	label: string,
) => ReactNode;

/**
 * A card per plan with every way to pay for it, then a table comparing them.
 * `buy` draws the button for one price; sample plans can't be bought, so they
 * get one that does nothing.
 */
export function PlanList({ page, buy }: { page: PlanPage; buy: BuyButton }) {
	const button: BuyButton = (plan, price, label) =>
		page.isSample ? (
			<button className="bd-btn" disabled type="button">
				Sample plan
			</button>
		) : (
			buy(plan, price, label)
		);
	return (
		<>
			{page.isSample ? (
				<p className="bd-plans__note">
					These are sample plans. Publish yours in Business Dash under Store,
					then Plans, and they appear here.
				</p>
			) : null}
			<div className="bd-plans__grid">
				{page.plans.map((plan) => (
					<PlanCard button={button} key={plan.id} plan={plan} />
				))}
			</div>
			<PlanComparison page={page} />
		</>
	);
}

function PlanCard({ plan, button }: { plan: PlanView; button: BuyButton }) {
	return (
		<article
			className={`bd-plan${plan.isFeatured ? " bd-plan--featured" : ""}`}
		>
			{plan.imageUrl ? (
				<img alt="" className="bd-plan__image" src={plan.imageUrl} />
			) : null}
			<div className="bd-plan__head">
				<h2 className="bd-plan__name">{plan.name}</h2>
				{plan.isFeatured ? (
					<span className="bd-plan__tag">Recommended</span>
				) : null}
			</div>
			{plan.tagline ? <p>{plan.tagline}</p> : null}
			{plan.price ? (
				<>
					<PlanPrice price={plan.price} />
					{plan.perPerson ? <p>{plan.perPerson}</p> : null}
					{plan.trial ? <p>{plan.trial}</p> : null}
					{button(plan, plan.price, `Choose ${plan.name}`)}
				</>
			) : null}
			{plan.description ? <p>{plan.description}</p> : null}
			{plan.features.length > 0 ? (
				<ul className="bd-plan__features">
					{plan.features.map((feature) => (
						<li
							className={feature.comingSoon ? "is-coming" : undefined}
							key={feature.text}
						>
							{feature.text}{" "}
							{feature.comingSoon ? (
								<span className="bd-plan__tag">Coming soon</span>
							) : null}
						</li>
					))}
				</ul>
			) : null}
			{plan.otherPrices.map((price) => (
				<div className="bd-plan__other" key={price.id}>
					<p>{price.label}</p>
					<PlanPrice price={price} />
					{button(plan, price, `Choose ${price.label}`)}
				</div>
			))}
		</article>
	);
}

function PlanPrice({ price }: { price: PlanPriceView }) {
	return (
		<>
			<p className="bd-plan__price">
				<strong>{price.amount}</strong>
				{price.per}
			</p>
			{price.promotion ? (
				<p className="bd-plan__promotion">{price.promotion}</p>
			) : null}
		</>
	);
}

function PlanComparison({ page }: { page: PlanPage }) {
	if (page.plans.filter((plan) => plan.features.length > 0).length < 2) {
		return null;
	}
	return (
		<>
			<h2 className="bd-plans__compare-title" id="compare-plans">
				Compare plans
			</h2>
			{/* Focusable, so the keyboard can scroll it on a narrow screen. */}
			<section
				aria-labelledby="compare-plans"
				className="bd-plans__compare"
				// biome-ignore lint/a11y/noNoninteractiveTabindex: a box that scrolls
				tabIndex={0}
			>
				<table>
					<thead>
						<tr>
							<th scope="col">Feature</th>
							{page.plans.map((plan) => (
								<th key={plan.id} scope="col">
									{plan.name}
								</th>
							))}
						</tr>
					</thead>
					<tbody>
						{page.comparison.map((row) => (
							<tr key={row.text}>
								<th scope="row">{row.text}</th>
								{page.plans.map((plan) => (
									<td key={plan.id}>
										<Included plan={plan} text={row.text} />
									</td>
								))}
							</tr>
						))}
					</tbody>
				</table>
			</section>
		</>
	);
}

function Included({ plan, text }: { plan: PlanView; text: string }) {
	const feature = plan.features.find((each) => each.text === text);
	if (feature?.comingSoon) return "Coming soon";
	return (
		<>
			<span aria-hidden="true">{feature ? "✓" : "–"}</span>
			<span className="bd-plans__sr">
				{feature ? "Included" : "Not included"}
			</span>
		</>
	);
}

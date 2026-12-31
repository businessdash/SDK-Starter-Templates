// [bd-file:subscriptions]
/** The plans page's parts: the billing switch, a card per plan, the comparison. */
import type { PlanPage, PlanPriceView, PlanView } from "@businessdash/sdk/plans";
import { html, type Raw } from "../html";

const line = (text: string | null | undefined) => (text ? html`<p>${text}</p>` : "");

/** Monthly or yearly. Links, so it works without JavaScript. */
export function billingSwitch(page: PlanPage): Raw | string {
	if (!page.periods.length) return "";
	return html`<nav class="bd-plans__switch" aria-label="Billing">${page.periods.map(
		(period) =>
			html`<a href="/subscriptions?billing=${period.id}"${period.selected ? html` aria-current="true"` : ""}>${period.label}</a>`,
	)}</nav>`;
}

/** A plan with every way to pay for it. */
export function planCard(page: PlanPage, plan: PlanView): Raw {
	return html`<article class="bd-plan ${plan.isFeatured ? "bd-plan--featured" : ""}">
		${plan.imageUrl ? html`<img class="bd-plan__image" src="${plan.imageUrl}" alt="" />` : ""}
		<div class="bd-plan__head">
			<h2 class="bd-plan__name">${plan.name}</h2>
			${plan.isFeatured ? html`<span class="bd-plan__tag">Recommended</span>` : ""}
		</div>
		${line(plan.tagline)}
		${
			plan.price
				? html`${priceLines(plan.price)}${line(plan.perPerson)}${line(plan.trial)}${buyButton(page, plan, plan.price, `Choose ${plan.name}`)}`
				: ""
		}
		${line(plan.description)}
		${
			plan.features.length
				? html`<ul class="bd-plan__features">${plan.features.map(
						(feature) =>
							html`<li class="${feature.comingSoon ? "is-coming" : ""}">${feature.text} ${feature.comingSoon ? html`<span class="bd-plan__tag">Coming soon</span>` : ""}</li>`,
					)}</ul>`
				: ""
		}
		${plan.otherPrices.map(
			(price) => html`<div class="bd-plan__other">
				${line(price.label)}${priceLines(price)}${buyButton(page, plan, price, `Choose ${price.label}`)}
			</div>`,
		)}
	</article>`;
}

function priceLines(price: PlanPriceView): Raw {
	return html`<p class="bd-plan__price"><strong>${price.amount}</strong>${price.per}</p>
		${price.promotion ? html`<p class="bd-plan__promotion">${price.promotion}</p>` : ""}`;
}

/** Posts to `/subscriptions/checkout`. Sample plans can't be bought. */
function buyButton(page: PlanPage, plan: PlanView, price: PlanPriceView, label: string): Raw {
	if (page.isSample) return html`<button class="bd-btn" type="button" disabled>Sample plan</button>`;
	return html`<form method="post" action="/subscriptions/checkout">
		<input type="hidden" name="planId" value="${plan.id}" />
		<input type="hidden" name="priceId" value="${price.id}" />
		<input type="hidden" name="billing" value="${page.period}" />
		<button class="bd-btn" type="submit">${label}</button>
	</form>`;
}

/** Which plan has what. Nothing with fewer than two plans to compare. */
export function planComparison(page: PlanPage): Raw | string {
	if (page.plans.filter((plan) => plan.features.length > 0).length < 2) return "";
	// The table's box is focusable, so the keyboard can scroll it on a narrow screen.
	return html`<h2 class="bd-plans__compare-title" id="compare-plans">Compare plans</h2>
		<section class="bd-plans__compare" aria-labelledby="compare-plans" tabindex="0">
			<table>
				<thead><tr><th scope="col">Feature</th>${page.plans.map((plan) => html`<th scope="col">${plan.name}</th>`)}</tr></thead>
				<tbody>${page.comparison.map(
					({ text }) =>
						html`<tr><th scope="row">${text}</th>${page.plans.map((plan) => html`<td>${included(plan, text)}</td>`)}</tr>`,
				)}</tbody>
			</table>
		</section>`;
}

function included(plan: PlanView, text: string): Raw | string {
	const feature = plan.features.find((each) => each.text === text);
	if (feature?.comingSoon) return "Coming soon";
	return html`<span aria-hidden="true">${feature ? "✓" : "–"}</span><span class="bd-plans__sr">${feature ? "Included" : "Not included"}</span>`;
}

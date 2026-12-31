// [bd-file:subscriptions]
/** The plans page's parts: a card per plan, and the table comparing them. */
import { el } from "/bd.js";

/**
 * A plan with every way to pay for it. `buy(price, label)` makes the button
 * for one price.
 */
export function planCard(plan, buy) {
	const text = (value) => (value ? el("p", {}, [value]) : null);
	return el("article", { class: `bd-plan${plan.isFeatured ? " bd-plan--featured" : ""}` }, [
		plan.imageUrl ? el("img", { class: "bd-plan__image", src: plan.imageUrl, alt: "" }) : null,
		el("div", { class: "bd-plan__head" }, [
			el("h2", { class: "bd-plan__name" }, [plan.name]),
			plan.isFeatured ? el("span", { class: "bd-plan__tag" }, ["Recommended"]) : null,
		]),
		text(plan.tagline),
		...(plan.price
			? [
					...priceLines(plan.price),
					text(plan.perPerson),
					text(plan.trial),
					buy(plan.price, `Choose ${plan.name}`),
				]
			: []),
		text(plan.description),
		plan.features.length
			? el(
					"ul",
					{ class: "bd-plan__features" },
					plan.features.map((feature) =>
						el("li", feature.comingSoon ? { class: "is-coming" } : {}, [
							`${feature.text} `,
							feature.comingSoon ? el("span", { class: "bd-plan__tag" }, ["Coming soon"]) : null,
						]),
					),
				)
			: null,
		...plan.otherPrices.map((price) =>
			el("div", { class: "bd-plan__other" }, [
				text(price.label),
				...priceLines(price),
				buy(price, `Choose ${price.label}`),
			]),
		),
	]);
}

function priceLines(price) {
	return [
		el("p", { class: "bd-plan__price" }, [el("strong", {}, [price.amount]), price.per]),
		price.promotion ? el("p", { class: "bd-plan__promotion" }, [price.promotion]) : null,
	];
}

/** Which plan has what. Empty with fewer than two plans to compare. */
export function planComparison(page) {
	if (page.plans.filter((plan) => plan.features.length > 0).length < 2) return [];
	return [
		el("h2", { class: "bd-plans__compare-title", id: "compare-plans" }, ["Compare plans"]),
		// Focusable, so the keyboard can scroll it on a narrow screen.
		el("section", { class: "bd-plans__compare", "aria-labelledby": "compare-plans", tabindex: "0" }, [
			el("table", {}, [
				el("thead", {}, [
					el("tr", {}, [
						el("th", { scope: "col" }, ["Feature"]),
						...page.plans.map((plan) => el("th", { scope: "col" }, [plan.name])),
					]),
				]),
				el(
					"tbody",
					{},
					page.comparison.map((row) =>
						el("tr", {}, [
							el("th", { scope: "row" }, [row.text]),
							...page.plans.map((plan) => el("td", {}, included(plan, row.text))),
						]),
					),
				),
			]),
		]),
	];
}

function included(plan, text) {
	const feature = plan.features.find((each) => each.text === text);
	if (feature?.comingSoon) return ["Coming soon"];
	return [
		el("span", { "aria-hidden": "true" }, [feature ? "✓" : "–"]),
		el("span", { class: "bd-plans__sr" }, [feature ? "Included" : "Not included"]),
	];
}

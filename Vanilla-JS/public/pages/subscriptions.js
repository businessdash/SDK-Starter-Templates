// [bd-file:subscriptions]
/**
 * /subscriptions — every plan with all its prices. `?billing=year` shows
 * yearly ones. The server works out what to show (`planPage` in the SDK).
 */
import { bd, el } from "/bd.js";
import { planCard, planComparison } from "/sections/plans.js";
import { pageHead } from "./_ui.js";
import { mountStoreNav } from "./_store-nav.js";

const errorNote = (text) =>
	el("p", { class: "bd-plans__note bd-plans__note--error", role: "alert" }, [text]);

export default async function render(root) {
	mountStoreNav();
	const params = new URLSearchParams(location.search);
	const head = [pageHead("Plans", "Pick the plan that suits you. You can cancel from your account.")];
	// The payment page sends the customer back with the session id.
	if (params.has("session_id")) {
		head.push(
			el("p", { class: "bd-plans__note", role: "status" }, [
				"Thank you. Your plan is in ",
				el("a", { href: "/my-account" }, ["your account"]),
				".",
			]),
		);
	}

	let page;
	try {
		page = await bd.subscriptions.plans(params.get("billing"));
	} catch {
		root.replaceChildren(
			...head,
			errorNote("We couldn't load the plans just now. Please try again in a minute."),
		);
		return;
	}

	const problem = el("div", {}, []);
	root.replaceChildren(
		...head,
		problem,
		...(page.periods.length ? [periodSwitch(page.periods)] : []),
		...(page.isSample
			? [
					el("p", { class: "bd-plans__note" }, [
						"These are sample plans. Publish yours in Business Dash under Store, then Plans, and they appear here.",
					]),
				]
			: []),
		el(
			"div",
			{ class: "bd-plans__grid" },
			page.plans.map((plan) => planCard(plan, (price, label) => buyButton(page, plan, price, label, problem))),
		),
		...planComparison(page),
	);
}

function periodSwitch(periods) {
	return el(
		"nav",
		{ class: "bd-plans__switch", "aria-label": "Billing" },
		periods.map(({ id, label, selected }) =>
			el("a", { href: `/subscriptions?billing=${id}`, ...(selected ? { "aria-current": "true" } : {}) }, [label]),
		),
	);
}

/** The server answers with the checkout page, or with sign-in and back here. */
function buyButton(page, plan, price, label, problem) {
	if (page.isSample) {
		return el("button", { class: "bd-btn", type: "button", disabled: "" }, ["Sample plan"]);
	}
	const button = el(
		"button",
		{
			class: "bd-btn",
			type: "button",
			onClick: async () => {
				button.disabled = true;
				button.textContent = "One moment…";
				problem.replaceChildren();
				try {
					const { url } = await bd.subscriptions.checkout({
						planId: plan.id,
						priceId: price.id,
						billing: page.period,
					});
					location.href = url;
				} catch {
					problem.replaceChildren(errorNote("We couldn't open the checkout. Please try again."));
					problem.scrollIntoView({ block: "center" });
					button.disabled = false;
					button.textContent = label;
				}
			},
		},
		[label],
	);
	return button;
}

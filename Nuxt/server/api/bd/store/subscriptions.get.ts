// [bd-file:subscriptions]
import { type PlanPage, planPage } from "@businessdash/sdk/plans";

/**
 * GET /api/bd/store/subscriptions?billing=year
 *
 * Everything the plans page shows, prices already written out. Until a plan is
 * published, or while the site has no keys, it holds made-up plans marked
 * `isSample`. A call that failed is null, so an outage never shows made-up
 * prices to customers.
 */
export type PlansResult = {
	page: PlanPage | null;
	/** Choosing a plan needs a signed-in customer; anyone else signs in first. */
	signedIn: boolean;
};

export default defineEventHandler(async (event): Promise<PlansResult> => {
	const { billing } = getQuery(event);
	const period = typeof billing === "string" ? billing : null;
	const bd = getBd();
	if (!bd) return { page: planPage([], { period }), signedIn: false };
	const [page, session] = await Promise.all([
		bd.subscriptions.listPlans().then(
			({ items }) => planPage(items, { period }),
			() => null,
		),
		getCustomerSession(event),
	]);
	return { page, signedIn: session !== null };
});

// [bd-file:subscriptions]
import type { PaywallAccess } from "@businessdash/sdk/paywall";

/**
 * GET /api/members: what /members shows, for customers with a plan.
 *
 * Put your own members-only content here rather than in the page. The browser
 * is only sent it when `access.allowed`. To ask for one plan instead of any,
 * name it: `customerPaywall(event, "pro", "/members")`.
 */
export type MembersResult = {
	access: PaywallAccess;
	content: { title: string; body: string } | null;
};

export default defineEventHandler(async (event): Promise<MembersResult> => {
	const access = await customerPaywall(event, null, "/members");
	if (!access.allowed) return { access, content: null };
	return {
		access,
		content: {
			title: "Members",
			body: "Thanks for being a customer. This page is only for customers with a plan.",
		},
	};
});

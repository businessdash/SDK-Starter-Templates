// [bd-file:subscriptions]
import { createServerFn } from "@tanstack/solid-start";

import { customerPaywall } from "./bd-plans-fns";

/**
 * What the members page shows, or where to send someone who can't see it. Put
 * your own members-only content here rather than in the route: the browser is
 * only sent it once the check has passed. To ask for one plan instead of any,
 * name it in place of `null`.
 */
export const getMembersPage = createServerFn({ method: "GET" }).handler(
	async (): Promise<
		| { allowed: true; title: string; body: string }
		| { allowed: false; href: string }
	> => {
		const access = await customerPaywall(null, "/members");
		if (!access.allowed) return { allowed: false, href: access.href };
		return {
			allowed: true,
			title: "Members",
			body: "Thanks for being a customer. This page is only for customers with a plan.",
		};
	},
);

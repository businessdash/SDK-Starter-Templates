// [bd-file:subscriptions]
import { redirect } from '@sveltejs/kit';

import { customerPaywall, SESSION_COOKIE } from '#lib/server/bd-portal.ts';
import type { PageServerLoad } from './$types';

/**
 * A page for customers with a plan. Put your own members-only content here
 * rather than in `+page.svelte`: the browser is only sent it once the check has
 * passed. To ask for one plan instead of any, name it in place of `null`.
 */
export const load: PageServerLoad = async ({ cookies }) => {
	const access = await customerPaywall(cookies.get(SESSION_COOKIE), null, '/members');
	if (!access.allowed) redirect(303, access.href);
	return {
		title: 'Members',
		body: 'Thanks for being a customer. This page is only for customers with a plan.'
	};
};

// [bd-file:subscriptions]
import type { PageServerLoad } from './$types';

// [bd:store]
import { getCartSnapshot } from '#lib/server/bd-store.ts';
// [/bd:store]
import { loadPlans } from '#lib/server/bd-store.ts';
import { getCustomerSession, SESSION_COOKIE } from '#lib/server/bd-portal.ts';

/**
 * The plans page. `?billing=year` shows yearly prices, so the switch is two
 * links and works without JavaScript. Choosing a plan goes through
 * `/api/bd/subscriptions/[id]/checkout`, for a signed-in customer; anyone else
 * signs in first and comes back here.
 */
export const load: PageServerLoad = async ({ cookies, url }) => {
	const [plans, session] = await Promise.all([
		loadPlans(url.searchParams.get('billing')),
		getCustomerSession(cookies.get(SESSION_COOKIE))
	]);
	// The cart badge in the store's sub-nav; a project without a store has none.
	let cartCount = 0;
	// [bd:store]
	cartCount = (await getCartSnapshot(cookies))?.itemCount ?? 0;
	// [/bd:store]
	return { plans, cartCount, signedIn: session !== null };
};

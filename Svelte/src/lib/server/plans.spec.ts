// [bd-file:subscriptions]
import { beforeEach, describe, expect, it, vi } from 'vitest';

vi.mock('$app/env/private', () => ({
	BD_API_KEY: 'bd_test',
	BD_SITE_ID: 'site',
	BD_PACKAGE_API_BASE_URL: 'https://bd.test',
	NODE_ENV: 'test'
}));
vi.mock('$app/env/public', () => ({
	PUBLIC_BD_SITE_ID: undefined,
	PUBLIC_BD_PACKAGE_API_BASE_URL: undefined
}));

/** Business Dash's answers, by the end of the path; anything else is a 500. */
let answers: Record<string, unknown> = {};
const asked: { url: string; headers: Headers; body: unknown }[] = [];
vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit) => {
	const url = String(input instanceof Request ? input.url : input);
	asked.push({
		url,
		headers: new Headers(init?.headers),
		body: init?.body ? JSON.parse(String(init.body)) : null
	});
	const path = Object.keys(answers).find((end) => new URL(url).pathname.endsWith(end));
	return path ? Response.json(answers[path]) : Response.json({ error: 'down' }, { status: 500 });
});

const { customerPaywall, startPlanCheckout } = await import('./bd-portal.ts');
const { loadPlans } = await import('./bd-store.ts');

beforeEach(() => {
	answers = {};
	asked.length = 0;
});

describe('the plans page', () => {
	it('shows samples until a plan is published', async () => {
		answers = { '/subscriptions': { items: [] } };
		const page = await loadPlans('year');
		expect(page?.isSample).toBe(true);
		expect(page?.period).toBe('year');
	});

	it('shows no samples when the call fails', async () => {
		expect(await loadPlans(null)).toBeNull();
	});

	it('checks out as the customer, for the price they chose', async () => {
		answers = {
			'/auth/me': {
				user: { id: 'u', email: null, firstName: null, lastName: null },
				organizationId: 'org',
				role: null
			},
			'/checkout': {
				sessionId: 'cs',
				stripeUrl: 'https://stripe.test/pay',
				amountCents: 100,
				currency: 'USD',
				interval: 'month'
			}
		};
		const urls = { successUrl: 'https://site.test/a', cancelUrl: 'https://site.test/b' };
		const res = await startPlanCheckout('token', 'plan', { priceId: 'price', ...urls });
		expect(res?.url).toBe('https://stripe.test/pay');
		const checkout = asked.find(({ url }) => url.endsWith('/checkout'));
		expect(checkout?.headers.get('X-BD-Session-Token')).toBe('token');
		expect(checkout?.body).toEqual({ priceId: 'price', ...urls });
	});
});

describe('the members page', () => {
	it('sends a visitor to sign in and back, without asking', async () => {
		const access = await customerPaywall(undefined, null, '/members');
		expect(access.href).toBe('/my-account?next=%2Fmembers');
		expect(asked).toHaveLength(0);
	});

	it('sends a customer without a plan to the plans', async () => {
		answers = { '/customer-portal/paywall': { allowed: false, reason: 'upgrade' } };
		const access = await customerPaywall('without', null, '/members');
		expect(access).toMatchObject({ allowed: false, href: '/store/subscriptions' });
	});

	it('opens for a customer with a plan, and asks once', async () => {
		answers = { '/customer-portal/paywall': { allowed: true, reason: 'plan' } };
		expect((await customerPaywall('with', null, '/members')).allowed).toBe(true);
		expect((await customerPaywall('with', null, '/members')).allowed).toBe(true);
		expect(asked).toHaveLength(1);
	});

	it('stays closed when Business Dash is down', async () => {
		expect((await customerPaywall('other', null, '/members')).allowed).toBe(false);
	});
});

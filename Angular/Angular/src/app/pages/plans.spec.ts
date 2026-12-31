// [bd-file:subscriptions]
import { TestBed } from "@angular/core/testing";
import { provideRouter, Router } from "@angular/router";
import { RouterTestingHarness } from "@angular/router/testing";
import { planPage } from "@businessdash/sdk/plans";
import { MembersPage } from "./members.page";
import { SubscriptionsPage } from "./subscriptions.page";

/** The site's own endpoints, by the start of the path; anything else is a 500. */
let answers: Record<string, unknown> = {};
const asked: { url: string; body: unknown }[] = [];

async function show(url: string): Promise<HTMLElement> {
	const harness = await RouterTestingHarness.create();
	await harness.navigateByUrl(url);
	await vi.waitFor(() => {
		harness.detectChanges();
		expect(harness.routeNativeElement?.textContent).not.toContain("Loading");
	});
	return harness.routeNativeElement as HTMLElement;
}

describe("plans and members", () => {
	beforeEach(() => {
		answers = {};
		asked.length = 0;
		vi.stubGlobal("fetch", async (input: string, init?: RequestInit) => {
			asked.push({ url: input, body: init?.body ? JSON.parse(String(init.body)) : null });
			const path = Object.keys(answers).find((start) => input.includes(start));
			return path ? Response.json(answers[path]) : new Response(null, { status: 500 });
		});
		TestBed.configureTestingModule({
			providers: [
				provideRouter([
					{ path: "subscriptions", component: SubscriptionsPage },
					{ path: "members", component: MembersPage },
				]),
			],
		});
	});
	afterEach(() => vi.unstubAllGlobals());

	it("shows samples that can't be bought", async () => {
		answers = { "/api/bd/subscriptions": { page: planPage([]), signedIn: true } };
		const page = await show("/subscriptions");
		expect(page.textContent).toContain("These are sample plans");
		const buttons = [...page.querySelectorAll<HTMLButtonElement>(".plan button")];
		expect(buttons.length).toBeGreaterThan(0);
		expect(buttons.every((button) => button.disabled)).toBe(true);
	});

	it("shows an error and no samples when the plans can't be loaded", async () => {
		answers = { "/api/bd/subscriptions": { page: null, signedIn: false } };
		const page = await show("/subscriptions");
		expect(page.textContent).toContain("We couldn't load our plans");
		expect(page.querySelector(".plan")).toBeNull();
	});

	it("asks for yearly prices, and sends the price that was chosen", async () => {
		const sample = planPage([], { period: "year" });
		answers = {
			"/checkout": { error: "You already have a plan." },
			"/api/bd/subscriptions": { page: { ...sample, isSample: false }, signedIn: true },
		};
		const page = await show("/subscriptions?billing=year");
		expect(asked.some(({ url }) => url.endsWith("/api/bd/subscriptions?billing=year"))).toBe(true);
		page.querySelector<HTMLButtonElement>(".plan button")?.click();
		await vi.waitFor(() =>
			expect(asked.find(({ url }) => url.endsWith("/checkout"))?.body).toEqual({
				priceId: sample.plans[0]?.price?.id,
				period: "year",
			}),
		);
	});

	it("shows the members page once the server has said yes", async () => {
		answers = { "/api/bd/members": { title: "Members", body: "Only for customers." } };
		const page = await show("/members");
		expect(page.textContent).toContain("Only for customers.");
		expect(TestBed.inject(Router).url).toBe("/members");
	});
});

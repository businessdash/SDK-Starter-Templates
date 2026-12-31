// [bd-file:subscriptions]
import { ChangeDetectionStrategy, Component, PLATFORM_ID, inject, signal } from "@angular/core";
import { isPlatformBrowser } from "@angular/common";
import { Title } from "@angular/platform-browser";
import { bdApi } from "../lib/bd-api.client";

/**
 * A page for customers with a plan. The server sends anyone else to sign in or
 * to the plans; its content is in src/server/members.ts.
 */
@Component({
	selector: "bd-members-page",
	changeDetection: ChangeDetectionStrategy.OnPush,
	template: `
		<div class="bd-page">
			@if (page(); as p) {
				<div class="bd-section__lead">
					<h1 class="bd-section__title">{{ p.title }}</h1>
				</div>
				<div class="bd-card members">
					<p>{{ p.body }}</p>
					<p>You can see or cancel your plan in <a href="/my-account">your account</a>.</p>
				</div>
			} @else if (failed()) {
				<div class="bd-empty">
					We couldn't open this page just now. Please try again in a few minutes.
				</div>
			} @else {
				<p class="bd-loading">Loading…</p>
			}
		</div>
	`,
})
export class MembersPage {
	readonly page = signal<{ title: string; body: string } | null>(null);
	readonly failed = signal(false);

	constructor() {
		inject(Title).setTitle("Members");
		if (isPlatformBrowser(inject(PLATFORM_ID))) void this.load();
	}

	private async load() {
		const res = await bdApi.members();
		if (!res) this.failed.set(true);
		else if ("href" in res) window.location.replace(res.href);
		else this.page.set(res);
	}
}

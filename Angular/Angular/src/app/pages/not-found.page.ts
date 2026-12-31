import {
	ChangeDetectionStrategy,
	Component,
	inject,
	RESPONSE_INIT,
} from "@angular/core";
import { Title } from "@angular/platform-browser";
import { RouterLink } from "@angular/router";

/** Any address the site doesn't have, with the 404 search engines need. */
@Component({
	selector: "bd-not-found-page",
	changeDetection: ChangeDetectionStrategy.OnPush,
	imports: [RouterLink],
	template: `
		<section class="section">
			<h1 class="section__title">Page not found</h1>
			<p>The link may be out of date, or the page may have moved.</p>
			<p class="store-links"><a routerLink="/">Back home</a></p>
		</section>
	`,
})
export class NotFoundPage {
	constructor() {
		inject(Title).setTitle("Page not found");
		// Null in the browser; set while the server draws the page.
		const response = inject(RESPONSE_INIT, { optional: true });
		if (response) response.status = 404;
	}
}

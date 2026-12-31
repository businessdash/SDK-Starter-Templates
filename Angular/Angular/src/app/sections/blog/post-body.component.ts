// [bd-file:blog]
import { ChangeDetectionStrategy, Component, computed, input } from "@angular/core";
import { BdFormComponent } from "@businessdash/sdk/angular";
import { splitPostForms } from "@businessdash/sdk/blog";

import { bdFormsClient } from "../../lib/bd-forms.client";

/**
 * The post's text, with its forms where the author put them. The HTML comes
 * from the server already rebuilt from an allowlist (`safePostHtml`,
 * src/app/shop/blog.ts); Angular's sanitizer checks it again. The source on
 * each submission is the post, so the lead says which one it came from.
 */
@Component({
	selector: "bd-post-body",
	changeDetection: ChangeDetectionStrategy.OnPush,
	imports: [BdFormComponent],
	styles: ":host { display: contents; }",
	template: `
		@for (part of parts(); track $index) {
			@if (part.kind === "form") {
				<div class="post__form">
					<bd-form [slug]="part.slug" [client]="client" [submitOptions]="submitOptions()" />
				</div>
			} @else {
				<div class="post__body" [innerHTML]="part.html"></div>
			}
		}
	`,
})
export class PostBodyComponent {
	readonly html = input.required<string>();
	readonly slug = input.required<string>();

	readonly client = bdFormsClient;
	readonly parts = computed(() => splitPostForms(this.html()));
	readonly submitOptions = computed(() => ({ source: `blog:${this.slug()}` }));
}

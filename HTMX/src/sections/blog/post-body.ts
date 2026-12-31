// [bd-file:blog]
import { splitPostForms } from "@businessdash/sdk/blog";
import { renderForm } from "../../form";
import { html, raw, type Raw } from "../../html";
import { safePostHtml } from "../../shop/blog";

/**
 * The post's text, rebuilt from an allowlist (`safePostHtml`, src/shop/blog.ts;
 * only that reaches the page), with its forms where the author put them. The
 * source on each submission is the post, so the lead says which one it came from.
 */
export async function postBody(content: string, slug: string): Promise<Raw> {
	const parts = await Promise.all(
		splitPostForms(safePostHtml(content)).map(async (part) =>
			part.kind === "form"
				? html`<div class="post__form">${await renderForm(part.slug, { source: `blog:${slug}` })}</div>`
				: html`<div class="post__body">${raw(part.html)}</div>`,
		),
	);
	return html`${parts}`;
}

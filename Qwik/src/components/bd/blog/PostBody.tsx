// [bd-file:blog]
import { splitPostForms } from "@businessdash/sdk/blog";
import type { FormSchema } from "@businessdash/sdk/forms";
import { PostForm } from "./PostForm";

/**
 * The post's text, with its forms where the author put them. `html` must come
 * from safePostHtml (src/lib/shop/blog.ts), which rebuilds it from an
 * allowlist. `forms` are the forms' schemas by slug, read in the page's loader.
 */
export function PostBody({
	html,
	slug,
	forms,
}: {
	html: string;
	slug: string;
	forms: Record<string, FormSchema>;
}) {
	return (
		<>
			{splitPostForms(html).map((part, index) => {
				if (part.kind === "html") {
					return (
						<div
							class="post__body"
							dangerouslySetInnerHTML={part.html}
							key={index}
						/>
					);
				}
				const schema = forms[part.slug];
				return schema ? (
					<PostForm key={index} post={slug} schema={schema} slug={part.slug} />
				) : null;
			})}
		</>
	);
}

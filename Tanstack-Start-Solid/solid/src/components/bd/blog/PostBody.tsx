// [bd-file:blog]
import { splitPostForms } from "@businessdash/sdk/blog";
import type { FormSchema } from "@businessdash/sdk/forms";
import { For, Show } from "solid-js";
import { PostForm } from "./PostForm";

/**
 * The post's HTML, as the server rebuilt it from an allowlist (safePostHtml,
 * src/lib/shop/blog.ts), so it carries no script, with its forms where the
 * author put them. `forms` are their schemas by slug, from the page's loader.
 */
export function PostBody(props: {
	html: string;
	slug: string;
	forms: Record<string, FormSchema>;
}) {
	return (
		<For each={splitPostForms(props.html)}>
			{(part) => (
				<Show
					when={part.kind === "form" ? props.forms[part.slug] : null}
					fallback={
						<div
							class="post__body"
							innerHTML={part.kind === "html" ? part.html : ""}
						/>
					}
				>
					{(schema) => <PostForm post={props.slug} schema={schema()} />}
				</Show>
			)}
		</For>
	);
}

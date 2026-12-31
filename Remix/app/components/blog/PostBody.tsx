// [bd-file:blog]
import { splitPostForms } from "@businessdash/sdk/blog";
import { Fragment } from "react";
import { PostForm } from "./PostForm";

/**
 * The post itself, with its forms where the author put them. `html` must
 * already be rebuilt by `safePostHtml` (see ./blog), which keeps only an
 * allowlist of tags and attributes.
 */
export function PostBody({ html, slug }: { html: string; slug: string }) {
	return splitPostForms(html).map((part, index) => (
		// biome-ignore lint/suspicious/noArrayIndexKey: the pieces of one post never move
		<Fragment key={index}>
			{part.kind === "form" ? (
				<PostForm form={part} post={slug} />
			) : (
				<div
					className="post__body"
					// biome-ignore lint/security/noDangerouslySetInnerHtml: rebuilt from an allowlist on the server (see ./blog)
					dangerouslySetInnerHTML={{ __html: part.html }}
				/>
			)}
		</Fragment>
	));
}

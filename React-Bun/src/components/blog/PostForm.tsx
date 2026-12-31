// [bd-file:blog]
import type { PostForm as PostFormData } from "@businessdash/sdk/blog";
import { BdForm } from "@businessdash/sdk/react";
import { bd } from "../../lib/bd";

/**
 * A form in a post. The source on each submission is the post, so the lead
 * says which one it came from.
 */
export function PostForm({ form, post }: { form: PostFormData; post: string }) {
	return (
		<div className="post__form">
			<BdForm
				client={bd}
				slug={form.slug}
				submitOptions={{ source: `blog:${post}` }}
			/>
		</div>
	);
}

// [bd-file:blog]
"use client";
import type { FormSubmitResult } from "@businessdash/sdk";
import type { PostForm as PostFormData } from "@businessdash/sdk/blog";
import { BdForm, type BdFormsClient } from "@businessdash/sdk/react";
import { useMemo } from "react";

import { api } from "@/trpc/react";

/**
 * A form in a post. The source on each submission is the post, so the lead
 * says which one it came from.
 */
export function PostForm({ form, post }: { form: PostFormData; post: string }) {
	const utils = api.useUtils();
	const { mutateAsync: submit } = api.bd.submitForm.useMutation();
	const client = useMemo<BdFormsClient>(
		() => ({
			forms: {
				schema: (slug) => utils.bd.formSchema.fetch({ slug }),
				submit: async (slug, data, opts) =>
					(await submit({
						slug,
						data,
						submitterEmail: opts?.submitterEmail,
						submitterName: opts?.submitterName,
						source: opts?.source,
					})) as FormSubmitResult,
			},
		}),
		[utils, submit],
	);
	return (
		<div className="post__form">
			<BdForm
				client={client}
				slug={form.slug}
				submitOptions={{ source: `blog:${post}` }}
			/>
		</div>
	);
}

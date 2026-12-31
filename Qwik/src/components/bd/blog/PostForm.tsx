// [bd-file:blog]
import { $, component$ } from "@builder.io/qwik";
import { server$ } from "@builder.io/qwik-city";
import type {
	FormSchema,
	FormSubmitOptions,
	FormSubmitResult,
} from "@businessdash/sdk/forms";
import { BdForm } from "@businessdash/sdk/qwik";

import { getBd } from "../../../lib/bd";

/** Runs on the server, so the key never reaches the browser. */
const submitPostForm = server$(async function (
	slug: string,
	payload: Record<string, unknown>,
	options: FormSubmitOptions,
): Promise<FormSubmitResult> {
	const bd = getBd();
	if (!bd) {
		return {
			ok: false,
			status: 0,
			reason: "network_error",
			message: "BD is not configured (missing env).",
		};
	}
	return await bd.forms.submit(slug, payload, options);
});

/**
 * A form in a post. The source on each submission is the post, so the lead
 * says which one it came from.
 */
export const PostForm = component$<{
	schema: FormSchema;
	slug: string;
	post: string;
}>(({ schema, slug, post }) => (
	<div class="post__form">
		<BdForm
			schema={schema}
			source={`blog:${post}`}
			submit$={$((payload: Record<string, unknown>, options: FormSubmitOptions) =>
				submitPostForm(slug, payload, options),
			)}
		>
			<p q:slot="success" class="bd-form__success">
				Thanks! Your answers were sent.
			</p>
		</BdForm>
	</div>
));

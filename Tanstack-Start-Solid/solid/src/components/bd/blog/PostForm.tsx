// [bd-file:blog]
import {
	type BdClient,
	BdForm,
	type FormSchema,
	type FormSubmitOptions,
	type FormSubmitResult,
} from "@businessdash/sdk/solid";

import { submitContactForm } from "../../../lib/bd-server-fns";

// The one call <BdForm> makes here, on the server, where the key is.
const client = {
	forms: {
		submit: async (
			slug: string,
			values: Record<string, unknown>,
			options?: FormSubmitOptions,
		) =>
			(await submitContactForm({
				data: { slug, values, source: options?.source },
			})) as FormSubmitResult,
	},
} as unknown as BdClient;

/**
 * A form in a post. The source on each submission is the post, so the lead
 * says which one it came from.
 */
export function PostForm(props: { schema: FormSchema; post: string }) {
	return (
		<div class="post__form">
			<BdForm
				client={client}
				schema={props.schema}
				slug={props.schema.slug}
				submitOptions={{ source: `blog:${props.post}` }}
			/>
		</div>
	);
}

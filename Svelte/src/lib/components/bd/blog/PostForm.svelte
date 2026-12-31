<!-- [bd-file:blog] -->
<script lang="ts">
	import {
		BdForm,
		type BdFormSubmitAction,
		type FormSchema,
		type FormSubmitResult
	} from '@businessdash/sdk/svelte';

	/**
	 * A form in a post. The source on each submission is the post, so the lead
	 * says which one it came from.
	 */
	let { schema, slug, post }: { schema: FormSchema; slug: string; post: string } = $props();

	const submitAction: BdFormSubmitAction = async (data, options) => {
		const res = await fetch(`/api/bd/forms/${encodeURIComponent(slug)}`, {
			method: 'POST',
			headers: { 'Content-Type': 'application/json' },
			body: JSON.stringify({ data, ...options })
		});
		if (!res.ok) throw new Error(await res.text());
		return (await res.json()) as FormSubmitResult;
	};
</script>

<div class="post__form">
	<BdForm {schema} {slug} {submitAction} submitOptions={{ source: `blog:${post}` }} />
</div>

<style>
	.post__form {
		margin: 2rem 0;
	}
</style>

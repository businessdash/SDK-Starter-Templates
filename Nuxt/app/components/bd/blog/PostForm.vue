<!-- [bd-file:blog] -->
<script setup lang="ts">
import type { PostForm } from "@businessdash/sdk/blog";
import { BdForm } from "@businessdash/sdk/vue";
import type {
	FormData,
	FormSchema,
	FormSubmitOptions,
	FormSubmitResult,
} from "@businessdash/sdk/vue";
import { computed } from "vue";

/**
 * A form in a post. The source on each submission is the post, so the lead
 * says which one it came from.
 */
const props = defineProps<{ form: PostForm; post: string }>();

// A plain string, so Nuxt doesn't try to match it against every route type.
const url = computed((): string => `/api/bd/forms/${encodeURIComponent(props.form.slug)}`);
const { data } = useFetch<unknown>(url);
const schema = computed(() => (data.value ?? null) as FormSchema | null);

async function submit(
	payload: FormData,
	options: FormSubmitOptions,
): Promise<FormSubmitResult> {
	try {
		return await $fetch<FormSubmitResult>(url.value, {
			method: "POST",
			body: { data: payload, ...options },
		});
	} catch (err) {
		const message =
			err && typeof err === "object" && "statusMessage" in err
				? String(err.statusMessage)
				: "Couldn't submit. Please try again.";
		return { ok: false, status: 0, reason: "server_error", message };
	}
}
</script>

<template>
	<div v-if="schema" class="post__form">
		<BdForm
			:schema="schema"
			:slug="form.slug"
			:submit-options="{ source: `blog:${post}` }"
			:on-submit="submit"
		/>
	</div>
</template>

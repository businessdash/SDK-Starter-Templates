<script setup lang="ts">
import { ref, useId } from "vue";
import { REVIEW_FAILED, REVIEW_THANKS } from "~/utils/account-work";

/**
 * Customer review form. Posts to `/api/bd/portal/submit-review`,
 * which validates and submits the review as the signed-in customer via
 * the BD customer portal. The review lands as `pending` until staff
 * moderates it. Only useful when the visitor is signed in — the page
 * gates rendering on session presence. `jobId` ties it to one of their jobs.
 */
const props = defineProps<{ jobId?: string }>();
const id = useId();
const rating = ref(5);
const title = ref("");
const body = ref("");
const submitting = ref(false);
const success = ref<string | null>(null);
const error = ref<string | null>(null);

async function handleSubmit() {
	submitting.value = true;
	success.value = null;
	error.value = null;
	try {
		await $fetch<{ ok: boolean; status: string }>(
			"/api/bd/portal/submit-review",
			{
				method: "POST",
				body: {
					rating: rating.value,
					title: title.value,
					body: body.value,
					jobId: props.jobId,
				},
			},
		);
		success.value = REVIEW_THANKS;
		title.value = "";
		body.value = "";
		rating.value = 5;
	} catch (err) {
		error.value =
			(err as { statusMessage?: string })?.statusMessage || REVIEW_FAILED;
	} finally {
		submitting.value = false;
	}
}
</script>

<template>
	<p v-if="success" class="account-job__sent">{{ success }}</p>
	<form v-else class="account-job__form" @submit.prevent="handleSubmit">
		<div>
			<label class="bd-label" :for="`${id}-rating`">Rating</label>
			<select :id="`${id}-rating`" v-model.number="rating" class="bd-select">
				<option v-for="n in 5" :key="n" :value="6 - n">
					{{ "★".repeat(6 - n) }} ({{ 6 - n }})
				</option>
			</select>
		</div>

		<div>
			<label class="bd-label" :for="`${id}-title`">Title (optional)</label>
			<input
				:id="`${id}-title`"
				v-model="title"
				class="bd-input"
				maxlength="200"
				placeholder="Great service"
			/>
		</div>

		<div>
			<label class="bd-label" :for="`${id}-body`">Your review</label>
			<textarea
				:id="`${id}-body`"
				v-model="body"
				class="bd-textarea"
				maxlength="5000"
				placeholder="Tell us how it went…"
				required
			></textarea>
		</div>

		<button
			class="bd-btn"
			:disabled="submitting || !body.trim()"
			type="submit"
		>
			{{ submitting ? "Submitting…" : "Submit review" }}
		</button>

		<p v-if="error" class="account-job__error">{{ error }}</p>
	</form>
</template>

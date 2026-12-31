<!-- [bd-file:blog] -->
<script setup lang="ts">
import { splitPostForms } from "@businessdash/sdk/blog";
import { computed } from "vue";
import PostForm from "./PostForm.vue";

/**
 * The post's body, with its forms where the author put them. `html` must
 * already be safe: the server rebuilds it from an allowlist (see `#shared/bd/blog`).
 */
const props = defineProps<{ html: string; slug: string }>();
const parts = computed(() => splitPostForms(props.html));
</script>

<template>
	<template v-for="(part, index) in parts" :key="index">
		<PostForm v-if="part.kind === 'form'" :form="part" :post="slug" />
		<!-- eslint-disable-next-line vue/no-v-html -->
		<div v-else class="post__body" v-html="part.html" />
	</template>
</template>

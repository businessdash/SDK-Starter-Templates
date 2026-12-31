<!-- [bd-file:subscriptions] -->
<script setup lang="ts">
/** Opens the checkout, or sign-in for a visitor. A sample plan can't be bought. */
defineProps<{
	label: string;
	isSample: boolean;
	signIn: string | null;
	busy: boolean;
	ghost?: boolean;
}>();
defineEmits<{ choose: [] }>();
</script>

<template>
	<button v-if="isSample" class="bd-btn bd-btn--ghost" disabled type="button">
		Sample
	</button>
	<a v-else-if="signIn" class="bd-btn" :class="{ 'bd-btn--ghost': ghost }" :href="signIn">
		{{ label }}
	</a>
	<button
		v-else
		class="bd-btn"
		:class="{ 'bd-btn--ghost': ghost }"
		:disabled="busy"
		type="button"
		@click="$emit('choose')"
	>
		{{ label }}
	</button>
</template>

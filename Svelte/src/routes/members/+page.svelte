<!-- [bd-file:subscriptions] -->
<script lang="ts">
	import Header from '#lib/components/bd/Header.svelte';
	import Footer from '#lib/components/bd/Footer.svelte';
	import type { PageData } from './$types';

	let { data }: { data: PageData } = $props();
</script>

<svelte:head><title>{data.title}</title></svelte:head>

<Header />

<main class="bd-section bd-section--narrow">
	<div class="bd-section__lead">
		<h1 class="bd-section__title">{data.title}</h1>
	</div>
	<div class="bd-card members">
		<p>{data.body}</p>
		<p>You can see or cancel your plan in <a href="/my-account">your account</a>.</p>
	</div>
</main>

<Footer />

<style>
	.members {
		padding: 1.75rem;
		display: flex;
		flex-direction: column;
		gap: 0.75rem;
	}
</style>

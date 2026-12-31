<!-- [bd-file:subscriptions] -->
<script setup lang="ts">
import BdHeader from "~/components/bd/BdHeader.vue";
import BdFooter from "~/components/bd/BdFooter.vue";
import type { MembersResult } from "../../server/api/members.get";

/** For customers with a plan; `server/api/members.get.ts` decides and has the words. */
const { data } = await useFetch<MembersResult>("/api/members");
const access = data.value?.access;
if (!access?.allowed) await navigateTo(access?.href ?? "/subscriptions");

useHead({ title: "Members — Your Business" });
</script>

<template>
	<div>
		<BdHeader />
		<main>
			<section v-if="data?.content" class="bd-section bd-section--narrow">
				<div class="bd-section__lead">
					<h1 class="bd-section__title">{{ data.content.title }}</h1>
				</div>
				<div class="bd-card members">
					<p>{{ data.content.body }}</p>
					<p>
						You can see or cancel your plan in
						<NuxtLink to="/my-account">your account</NuxtLink>.
					</p>
				</div>
			</section>
		</main>
		<BdFooter />
	</div>
</template>

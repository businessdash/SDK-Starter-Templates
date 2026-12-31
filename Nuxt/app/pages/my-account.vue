<script setup lang="ts">
import { BdSignIn } from "@businessdash/sdk/vue";
import { computed } from "vue";
// [bd:subscriptions]
import { usePaywall } from "@businessdash/sdk/vue";
import { ref } from "vue";
// [/bd:subscriptions]
import BdHeader from "~/components/bd/BdHeader.vue";
import BdFooter from "~/components/bd/BdFooter.vue";
import ReviewForm from "~/components/bd/ReviewForm.vue";
import { formatMoney } from "~/composables/useCart";
import { jobGroups, jobLine, jobName, jobsNotice } from "~/utils/account-work";
// [bd:subscriptions]
import { shortDate } from "~/utils/account-work";
// [/bd:subscriptions]
import type { PortalContext } from "../../server/api/bd/portal/context.get";

/**
 * Customer account page. Reads the validated session + work bundle from
 * `/api/bd/portal/context` (which checks the `bd_session` cookie
 * server-side). Signed out, it shows the business's own sign-in screen
 * (`<BdSignIn>`: name, logo and brand colours from BD; password, emailed
 * codes, and "Continue with Google / Apple / GitHub / Discord" — WorkOS
 * underneath, through the `/api/bd-auth/*` handler, which sets the cookie).
 */
const { data } = await useFetch<PortalContext>("/api/bd/portal/context");
const route = useRoute();
const start = computed(() =>
	route.query.start === "create" ? "createAccount" : "signIn",
);
// Where sign-in returns to: a path on this site, or the account page.
const next = computed(() => {
	const raw = typeof route.query.next === "string" ? route.query.next : "";
	return raw.startsWith("/") && !raw.startsWith("//") && !raw.startsWith("/\\")
		? raw
		: "/my-account";
});

const session = computed(() => data.value?.session ?? null);
const work = computed(() => data.value?.work ?? null);
const notice = computed(() => jobsNotice(work.value));
const groups = computed(() => jobGroups(work.value?.jobs ?? []));

// [bd:subscriptions]
const plan = computed(() => data.value?.plan ?? null);
// One answer for the whole site, kept in the browser, and asked again when
// the customer comes back from checkout.
const access = usePaywall();
const isMember = computed(
	() => access.value?.allowed ?? plan.value?.hasAccess ?? false,
);
// What just happened wins over the stored status, which lags until the
// payment provider confirms.
const planChange = ref<{ cancelAtPeriodEnd: boolean; accessUntil: string | null } | null>(
	null,
);
const planError = ref<string | null>(null);
const cancelPending = computed(
	() => planChange.value?.cancelAtPeriodEnd ?? plan.value?.cancelledButActive ?? false,
);
const accessUntil = computed(
	() => planChange.value?.accessUntil ?? plan.value?.expiresAt ?? null,
);
async function changePlan(intent: "cancel" | "resume") {
	planError.value = null;
	try {
		planChange.value = await $fetch<{ cancelAtPeriodEnd: boolean; accessUntil: string | null }>(
			"/api/bd/portal/plan",
			{ method: "POST", body: { intent } },
		);
	} catch {
		planError.value = "We couldn't change your plan. Please try again.";
	}
}
// [/bd:subscriptions]

useHead({ title: "My account — Your Business" });
</script>

<template>
	<div>
		<BdHeader />
		<main>
			<section class="bd-section bd-section--narrow">
				<!-- Portal not configured: graceful no-op. -->
				<template v-if="!data?.configured">
					<div class="bd-section__lead">
						<span class="bd-section__eyebrow">Account</span>
						<h1 class="bd-section__title">My account</h1>
					</div>
					<div class="bd-empty">
						Customer accounts aren't connected yet. Set the BD env vars
						(<code>NUXT_BD_API_KEY</code>, <code>NUXT_BD_PACKAGE_API_BASE_URL</code>)
						to enable sign-in.
					</div>
				</template>

				<!-- Configured but signed out: the sign-in screen. -->
				<template v-else-if="!session">
					<div class="bd-card account-signin">
						<ClientOnly>
							<BdSignIn
								:start="start"
								:redirect-to="next"
								:brand="{
									tagline: 'Access your jobs, quotes, invoices, and leave a review.',
								}"
							/>
						</ClientOnly>
					</div>
				</template>

				<!-- Signed in: session summary + work bundle + review form. -->
				<template v-else>
					<div class="bd-section__lead">
						<span class="bd-section__eyebrow">Account</span>
						<h1 class="bd-section__title">My account</h1>
						<p class="bd-section__sub">
							{{
								session.firstName
									? `Welcome back, ${session.firstName}.`
									: "Your jobs, quotes, and invoices live here."
							}}
						</p>
					</div>

					<div class="bd-card account-summary">
						<div>
							<div class="bd-label">Signed in as</div>
							<div>{{ session.email }}</div>
						</div>
						<a class="bd-btn bd-btn--ghost" href="/api/bd-auth/sign-out">
							Sign out
						</a>
					</div>

					<div v-if="work && !work.unlinked" class="account-work">
						<div class="bd-card account-stat">
							<span class="account-stat__num">{{ work.summary.openJobCount }}</span>
							<span class="account-stat__label">Open jobs</span>
						</div>
						<div class="bd-card account-stat">
							<span class="account-stat__num">
								{{ work.summary.pendingQuoteCount }}
							</span>
							<span class="account-stat__label">Pending quotes</span>
						</div>
						<div class="bd-card account-stat">
							<span class="account-stat__num">
								{{ work.summary.unpaidInvoiceCount }}
							</span>
							<span class="account-stat__label">Unpaid invoices</span>
						</div>
						<div class="bd-card account-stat">
							<span class="account-stat__num">
								{{ formatMoney(work.summary.unpaidBalance) }}
							</span>
							<span class="account-stat__label">Balance due</span>
						</div>
					</div>

					<!-- [bd:subscriptions] -->
					<div class="bd-card account-plan">
						<h3>Your plan</h3>
						<template v-if="plan?.hasAccess">
							<div>
								<strong>{{ plan.plan?.name ?? "Subscription" }}</strong>
								<span class="bd-badge">{{ cancelPending ? "Cancelled" : "Active" }}</span>
							</div>
							<p v-if="plan.type === 'lifetime'">Yours for good. Nothing renews.</p>
							<template v-else-if="cancelPending">
								<p>
									It won't renew. You keep everything{{
										accessUntil ? ` until ${shortDate(accessUntil)}` : ""
									}}.
								</p>
								<button class="bd-btn" type="button" @click="changePlan('resume')">
									Keep my plan
								</button>
							</template>
							<template v-else>
								<p>
									{{ accessUntil ? `Renews ${shortDate(accessUntil)}.` : "Renews automatically." }}
								</p>
								<button
									class="bd-btn bd-btn--ghost"
									type="button"
									@click="changePlan('cancel')"
								>
									Cancel plan
								</button>
							</template>
						</template>
						<template v-else>
							<p>You don't have a plan yet.</p>
						</template>
						<NuxtLink v-if="isMember" class="bd-btn bd-btn--ghost" to="/members">
							Members
						</NuxtLink>
						<NuxtLink v-else class="bd-btn" to="/subscriptions">See plans</NuxtLink>
						<p v-if="planError" class="plan-error">{{ planError }}</p>
					</div>
					<!-- [/bd:subscriptions] -->

					<div v-if="notice" class="bd-empty account__section">{{ notice }}</div>
					<section
						v-for="group in notice ? [] : groups"
						:key="group.title"
						class="account__section"
					>
						<h2 class="account__sectionTitle">{{ group.title }}</h2>
						<ul class="account__list">
							<li v-for="job in group.jobs" :key="job.id" class="bd-card account-job">
								<div class="account-job__head">
									<div>
										<h3>{{ jobName(job) }}</h3>
										<p class="account-job__meta">{{ jobLine(job) }}</p>
									</div>
									<span
										class="bd-badge"
										:class="{ 'bd-badge--active': !group.completed }"
									>
										{{ group.completed ? "Completed" : "In progress" }}
									</span>
								</div>
								<details class="account-job__review">
									<summary>★ Leave a review</summary>
									<ReviewForm :job-id="job.id" />
								</details>
							</li>
						</ul>
					</section>

					<p class="account-delete">
						<a href="/api/bd-auth/delete-account">Delete my account</a>
					</p>
				</template>
			</section>
		</main>
		<BdFooter />
	</div>
</template>

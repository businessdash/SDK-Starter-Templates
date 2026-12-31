/** /my-account — customer portal: session, work bundle, review submission. */
import { jobGroups, jobLine, jobName, jobsNotice, REVIEW_FAILED, REVIEW_THANKS } from "/account-work.js";
// [bd:subscriptions]
import { shortDate } from "/account-work.js";
// [/bd:subscriptions]
import { bd, el } from "/bd.js";
import { errBox, pageHead } from "./_ui.js";

export default async function render(root) {
	root.replaceChildren(pageHead("My account"), el("p", { class: "page__loading" }, ["Loading…"]));
	let data;
	try {
		data = await bd.portal.work();
	} catch (err) {
		root.replaceChildren(pageHead("My account"), errBox(err));
		return;
	}

	const nodes = [pageHead("My account")];

	if (!data?.signedIn) {
		// The business's own sign-in screen (name, logo and brand colours from
		// BD): password, emailed codes, and "Continue with Google / Apple /
		// GitHub / Discord" — WorkOS underneath, through the server's
		// /api/bd-auth, which sets the session cookie.
		const { mountBdSignIn } = await import("/_sdk/sign-in.js");
		const card = el("div", { class: "signin-card" });
		nodes.push(card);
		root.replaceChildren(...nodes);
		mountBdSignIn(card, {
			start: new URLSearchParams(location.search).get("start") === "create" ? "createAccount" : "signIn",
			redirectTo: signInReturn(),
			brand: { tagline: "Sign in to see your jobs and invoices." },
		});
		return;
	}

	const u = data.user ?? {};
	nodes.push(
		el("div", { class: "account-head" }, [
			el("p", {}, [u.firstName ? `Welcome back, ${u.firstName}.` : "Your jobs, quotes, and invoices live here."]),
			el("a", { class: "btn btn--ghost btn--sm", href: "/api/bd-auth/sign-out" }, ["Sign out"]),
		]),
	);

	// [bd:subscriptions]
	nodes.push(planSection(data.plan ?? null));
	// [/bd:subscriptions]
	const notice = jobsNotice(data.work);
	if (notice) nodes.push(el("div", { class: "bd-empty account__section" }, [notice]));
	else nodes.push(...jobGroups(data.work.jobs).map(jobSection));
	nodes.push(el("p", { class: "muted" }, [el("a", { href: "/api/bd-auth/delete-account" }, ["Delete my account"])]));
	root.replaceChildren(...nodes);
}

/** Where sign-in returns to: a path on this site, or the account page. */
function signInReturn() {
	const raw = new URLSearchParams(location.search).get("next") ?? "";
	return raw.startsWith("/") && !raw.startsWith("//") && !raw.startsWith("/\\") ? raw : "/my-account";
}

// [bd:subscriptions]

/** The customer's plan, with Cancel, or Keep my plan while a cancel is pending. */
function planSection(plan) {
	const section = el("section", { class: "review-form" }, []);
	// What just happened wins over the stored status, which lags until the
	// payment provider confirms.
	let cancelPending = plan?.cancelledButActive ?? false;
	let until = plan?.expiresAt ?? null;

	function draw() {
		const head = el("h2", { class: "section-title" }, ["Your plan"]);
		if (!plan?.hasAccess) {
			section.replaceChildren(
				head,
				el("p", { class: "muted" }, ["You don't have a plan yet."]),
				el("a", { class: "btn btn--primary", href: "/subscriptions" }, ["See plans"]),
			);
			return;
		}
		const name = el("p", {}, [
			el("strong", {}, [plan.plan?.name ?? "Subscription"]),
			` · ${cancelPending ? "Cancelled" : "Active"}`,
		]);
		const members = el("p", {}, [el("a", { class: "btn", href: "/members" }, ["Members page"])]);
		if (plan.type === "lifetime") {
			section.replaceChildren(head, name, el("p", { class: "muted" }, ["Yours for good. Nothing renews."]), members);
			return;
		}
		const line = cancelPending
			? `It won't renew. You keep everything${until ? ` until ${shortDate(until)}` : ""}.`
			: until
				? `Renews ${shortDate(until)}.`
				: "Renews automatically.";
		const msg = el("p", { class: "rf__msg" }, []);
		const btn = el(
			"button",
			{
				class: cancelPending ? "btn btn--primary" : "btn btn--ghost",
				type: "button",
				onClick: async () => {
					btn.disabled = true;
					try {
						const res = await bd.portal.changePlan(cancelPending ? "resume" : "cancel");
						cancelPending = res.cancelAtPeriodEnd;
						until = res.accessUntil ?? until;
						draw();
					} catch {
						msg.textContent = "We couldn't change your plan. Please try again.";
						btn.disabled = false;
					}
				},
			},
			[cancelPending ? "Keep my plan" : "Cancel plan"],
		);
		section.replaceChildren(head, name, el("p", { class: "muted" }, [line]), btn, msg, members);
	}

	draw();
	return section;
}
// [/bd:subscriptions]

/** Current or past jobs, each with its review form. */
function jobSection(group) {
	return el("section", { class: "account__section" }, [
		el("h2", { class: "account__sectionTitle" }, [group.title]),
		el("ul", { class: "account__list" }, group.jobs.map((job) =>
			el("li", { class: "bd-card account-job" }, [
				el("div", { class: "account-job__head" }, [
					el("div", {}, [
						el("h3", {}, [jobName(job)]),
						el("p", { class: "account-job__meta" }, [jobLine(job)]),
					]),
					el("span", { class: group.completed ? "bd-badge" : "bd-badge bd-badge--active" }, [
						group.completed ? "Completed" : "In progress",
					]),
				]),
				el("details", { class: "account-job__review" }, [
					el("summary", {}, ["★ Leave a review"]),
					reviewForm(job.id),
				]),
			]),
		)),
	]);
}

function reviewForm(jobId) {
	const field = (label, input) => el("label", {}, [el("span", { class: "bd-label" }, [label]), input]);
	const rating = el(
		"select",
		{ class: "bd-select" },
		[5, 4, 3, 2, 1].map((n) => el("option", { value: String(n) }, [`${"★".repeat(n)} (${n})`])),
	);
	const title = el("input", { class: "bd-input", maxlength: "200" });
	const text = el("textarea", { class: "bd-textarea", maxlength: "5000", required: "" });
	const msg = el("p", { class: "account-job__error" }, []);
	const btn = el("button", { class: "bd-btn", type: "submit" }, ["Submit review"]);
	const form = el("form", { class: "account-job__form" }, [
		field("Rating", rating),
		field("Title (optional)", title),
		field("Your review", text),
		btn,
		msg,
	]);
	form.addEventListener("submit", async (event) => {
		event.preventDefault();
		btn.disabled = true;
		btn.textContent = "Submitting…";
		msg.textContent = "";
		try {
			await bd.portal.submitReview({
				rating: Number(rating.value),
				title: title.value.trim() || undefined,
				body: text.value.trim(),
				jobId,
			});
			form.replaceWith(el("p", { class: "account-job__sent" }, [REVIEW_THANKS]));
		} catch {
			msg.textContent = REVIEW_FAILED;
			btn.disabled = false;
			btn.textContent = "Submit review";
		}
	});
	return form;
}

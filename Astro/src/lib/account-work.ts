/**
 * The signed-in customer's jobs, the way /my-account shows them: current and
 * past, each with its status and dates. The same file is in every starter.
 */
export type AccountJob = {
	id: string;
	name: string | null;
	status: string;
	startDate: string | null;
	dueDate: string | null;
	statusCompletedAt: string | null;
};

export const REVIEW_THANKS =
	"Thanks! Your review was submitted and will appear once it's approved.";
export const REVIEW_FAILED =
	"We couldn't submit your review. You may need to be signed in to your account.";

/** "Sep 3, 2026", or null. UTC, so the server and the browser agree. */
export function shortDate(iso: string | null | undefined): string | null {
	const time = iso ? Date.parse(iso) : Number.NaN;
	if (Number.isNaN(time)) return null;
	return new Date(time).toLocaleDateString("en-US", {
		year: "numeric",
		month: "short",
		day: "numeric",
		timeZone: "UTC",
	});
}

/** What to say in place of the jobs, or null when there are some to list. */
export function jobsNotice(
	work: { unlinked: boolean; jobs: readonly unknown[] } | null | undefined,
): string | null {
	if (!work) {
		return "We couldn't load your jobs just now. Please try again in a minute.";
	}
	if (work.unlinked) {
		return "We couldn't find any jobs linked to your account yet. Once we've started work for you, it'll show up here.";
	}
	return work.jobs.length === 0 ? "You don't have any jobs yet." : null;
}

/** Current jobs, then past ones. A group with nothing in it is left out. */
export function jobGroups<T extends AccountJob>(
	jobs: readonly T[],
): { title: string; completed: boolean; jobs: T[] }[] {
	return [
		{
			title: "Current jobs",
			completed: false,
			jobs: jobs.filter((job) => !job.statusCompletedAt),
		},
		{
			title: "Past jobs",
			completed: true,
			jobs: jobs.filter((job) => job.statusCompletedAt),
		},
	].filter((group) => group.jobs.length > 0);
}

export function jobName(job: AccountJob): string {
	return job.name?.trim() || "Service job";
}

/** "In Progress · Started Sep 3, 2026 · Due Sep 10, 2026" */
export function jobLine(job: AccountJob): string {
	const status = job.status
		.replace(/[_-]+/g, " ")
		.replace(/\b\w/g, (letter) => letter.toUpperCase());
	const done = shortDate(job.statusCompletedAt);
	const started = shortDate(job.startDate);
	const due = job.statusCompletedAt ? null : shortDate(job.dueDate);
	return [
		status,
		done ? `Completed ${done}` : started ? `Started ${started}` : null,
		due ? `Due ${due}` : null,
	]
		.filter(Boolean)
		.join(" · ");
}

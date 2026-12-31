import { ChangeDetectionStrategy, Component, input, signal } from "@angular/core";
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from "@angular/forms";
import { REVIEW_FAILED, REVIEW_THANKS } from "../lib/account-work";
import { bdApi } from "../lib/bd-api.client";

/** The review form in a job's card on /my-account (→ `/api/bd/portal/review`). */
@Component({
	selector: "bd-job-review-form",
	changeDetection: ChangeDetectionStrategy.OnPush,
	imports: [ReactiveFormsModule],
	template: `
		@if (state() === "sent") {
			<p class="account-job__sent">{{ thanks }}</p>
		} @else {
			<form class="account-job__form" [formGroup]="form" (ngSubmit)="submit()">
				<label>
					<span class="bd-label">Rating</span>
					<select class="bd-select" formControlName="rating">
						@for (n of [5, 4, 3, 2, 1]; track n) {
							<option [value]="n">{{ "★".repeat(n) }} ({{ n }})</option>
						}
					</select>
				</label>
				<label>
					<span class="bd-label">Title (optional)</span>
					<input class="bd-input" formControlName="title" maxlength="200" />
				</label>
				<label>
					<span class="bd-label">Your review</span>
					<textarea class="bd-textarea" formControlName="body" maxlength="5000" rows="3"></textarea>
				</label>
				<button class="bd-btn" type="submit" [disabled]="form.invalid || state() === 'sending'">
					{{ state() === "sending" ? "Submitting…" : "Submit review" }}
				</button>
				@if (state() === "failed") {
					<p class="account-job__error">{{ failed }}</p>
				}
			</form>
		}
	`,
})
export class JobReviewFormComponent {
	readonly jobId = input.required<string>();
	readonly state = signal<"idle" | "sending" | "sent" | "failed">("idle");
	readonly thanks = REVIEW_THANKS;
	readonly failed = REVIEW_FAILED;

	readonly form = new FormGroup({
		rating: new FormControl(5, { nonNullable: true }),
		title: new FormControl("", { nonNullable: true }),
		body: new FormControl("", { nonNullable: true, validators: [Validators.required] }),
	});

	async submit() {
		if (this.form.invalid) return;
		this.state.set("sending");
		const { rating, title, body } = this.form.getRawValue();
		const res = await bdApi.submitReview({
			rating: Number(rating),
			...(title.trim() ? { title: title.trim() } : {}),
			body,
			jobId: this.jobId(),
		});
		this.state.set(res?.ok ? "sent" : "failed");
	}
}

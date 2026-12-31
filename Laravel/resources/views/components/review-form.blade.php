{{-- A review of the business, or of one job with :job-id. One that was refused
     comes back with what was written (PortalController::submitReview). --}}
@props(['jobId' => null])
@php
    $mine = session('review_error') && old('jobId') === $jobId;
    $field = 'review-'.($jobId ?? 'business');
    $rating = $mine ? (int) old('rating') : 5;
@endphp
<form method="POST" action="{{ route('portal.review') }}" class="review-form">
    @csrf
    @if ($mine)
        <p class="notice notice-error" role="alert">{{ session('review_error') }}</p>
    @endif
    @if ($jobId)
        <input type="hidden" name="jobId" value="{{ $jobId }}">
    @endif
    <label for="{{ $field }}-rating">Rating</label>
    <select id="{{ $field }}-rating" name="rating">
        @for ($i = 5; $i >= 1; $i--)
            <option value="{{ $i }}" @selected($i === $rating)>{{ str_repeat('★', $i) }} ({{ $i }})</option>
        @endfor
    </select>
    <label for="{{ $field }}-title">Title (optional)</label>
    <input id="{{ $field }}-title" name="title" maxlength="200" placeholder="Great service" value="{{ $mine ? old('title') : '' }}">
    <label for="{{ $field }}-body">Your review</label>
    <textarea id="{{ $field }}-body" name="body" required maxlength="5000" placeholder="Tell us how it went…">{{ $mine ? old('body') : '' }}</textarea>
    <button type="submit">Submit review</button>
</form>

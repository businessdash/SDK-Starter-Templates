{{-- The customer's dashboard: their plan, their jobs (each can be reviewed),
     and their account. The words come from App\Support\CustomerAccount. --}}
@extends('layout')
@section('title', 'My account')
@section('content')
    <div class="account-head">
        <div>
            <h1>My account</h1>
            @if (data_get($user, 'firstName'))
                <p>Welcome back, {{ data_get($user, 'firstName') }}.</p>
            @else
                <p>Your jobs, quotes, and invoices live here.</p>
            @endif
            <p class="muted">Signed in as {{ data_get($user, 'email') ?? 'a customer' }}.</p>
        </div>
        <a href="/api/bd-auth/sign-out">Sign out</a>
    </div>

    @if (session('review_status'))
        <p class="notice" role="status">{{ session('review_status') }}</p>
    @endif

    @if ($planSection)
        <section>
            <h2>Your plan</h2>
            <div class="card">
                @if ($plan = $planSection['plan'])
                    <div class="account-head">
                        <h3>{{ $plan['name'] }}</h3>
                        <span @class(['account-badge', 'account-badge-on' => $plan['active']])>{{ $plan['badge'] }}</span>
                    </div>
                    <p class="muted">{{ $plan['text'] }}</p>
                    @if ($plan['intent'])
                        <form method="POST" action="{{ route('portal.plan') }}">
                            @csrf
                            <input type="hidden" name="intent" value="{{ $plan['intent'] }}">
                            <button type="submit">{{ $plan['button'] }}</button>
                        </form>
                    @endif
                @elseif ($planSection['none'])
                    <p class="muted">You don't have a plan yet.</p>
                    @if ($planSection['offers'])
                        <a class="button" href="{{ route('subscriptions') }}">See plans</a>
                    @endif
                @endif
                @if ($planSection['failed'])
                    <p class="notice notice-error" role="alert">We couldn't change your plan. Please try again.</p>
                @endif
            </div>
        </section>
    @endif

    @if ($work === null)
        <p class="notice notice-error" role="alert">We couldn't load your jobs just now. Please try again in a minute.</p>
    @elseif ($work['unlinked'])
        <p class="muted">We couldn't find any jobs linked to your account yet. Once we've started work for you, it'll show up here.</p>
    @elseif (! $work['current'] && ! $work['past'])
        <p class="muted">You don't have any jobs yet.</p>
    @else
        @foreach (['Current jobs' => $work['current'], 'Past jobs' => $work['past']] as $heading => $jobs)
            @if ($jobs)
                <section>
                    <h2>{{ $heading }}</h2>
                    <ul class="account-jobs">
                        @foreach ($jobs as $job)
                            <li class="card">
                                <div class="account-head">
                                    <div>
                                        <h3>{{ $job['name'] }}</h3>
                                        <p class="muted">{{ $job['line'] }}</p>
                                    </div>
                                    <span @class(['account-badge', 'account-badge-on' => ! $job['completed']])>{{ $job['badge'] }}</span>
                                </div>
                                <details{{ session('review_error') && old('jobId') === $job['id'] ? ' open' : '' }}>
                                    <summary>★ Leave a review</summary>
                                    <x-review-form :job-id="$job['id']" />
                                </details>
                            </li>
                        @endforeach
                    </ul>
                </section>
            @endif
        @endforeach
    @endif

    <section>
        <h2>Review our business</h2>
        <x-review-form />
    </section>

    <p><a href="{{ route('members') }}">Members page</a></p>
    <p class="muted"><a href="/api/bd-auth/delete-account">Delete my account</a></p>
@endsection

{{--
    What to show in place of something kept for paying customers:

        @paywall('pro')
            …
        @else
            <x-paywall-notice name="pro" />
        @endpaywall
--}}
@props(['name' => null, 'access' => null])
@php
    $access ??= \App\Bd\Bd::paywall($name);
    [$title, $body, $action] = match ($access->reason) {
        'sign_in' => ['Sign in to see this', 'This is for customers with a plan. Sign in to check yours.', 'Sign in'],
        'upgrade' => ['This is part of a paid plan', 'Choose a plan to open it.', 'See plans'],
        default => ['We couldn\'t check your plan', 'Please try again in a minute.', null],
    };
@endphp
@pushOnce('head')
    <link rel="stylesheet" href="/bd-plans.css">
@endPushOnce
@unless ($access->allowed)
    <section {{ $attributes->merge(['class' => 'bd-paywall']) }}>
        <h2>{{ $title }}</h2>
        <p>{{ $body }}</p>
        @if ($action)
            <p><a class="button bd-paywall__action" href="{{ $access->href }}">{{ $action }}</a></p>
        @endif
    </section>
@endunless

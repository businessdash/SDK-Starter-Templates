{{-- The plans, worked out in App\Bd\Plans. Monthly / Yearly is a pair of links
     and every buy button posts, so the page works without JavaScript. --}}
@extends('layout')
@section('title', 'Plans')
@push('head')
    <link rel="stylesheet" href="/bd-plans.css">
@endpush
@section('subnav')
    <x-store-nav :count="$cartCount" />
@endsection
@section('main_class', 'plans')
@section('content')
    <h1>Plans</h1>
    <p class="muted">Pick the one that suits you. You can change or cancel it from your account.</p>
    @if (request('status') === 'success')
        <p class="notice" role="status">Thank you. Your plan will show on <a href="{{ route('portal') }}">your account</a> in a moment.</p>
    @elseif (request('status') === 'cancelled')
        <p class="notice" role="status">You left before paying, so nothing was charged.</p>
    @endif
    @if (session('subscription_error'))
        <p class="notice notice-error" role="alert">{{ session('subscription_error') }}</p>
    @endif

    @if ($page === null)
        <p class="notice notice-error" role="alert">We couldn't load the plans just now. Please try again in a minute.</p>
    @else
        @if ($page['isSample'])
            <p class="plans-note">These are sample plans. Publish yours in Business Dash under Store, then Plans, and they appear here.</p>
        @endif

        @if ($page['periods'])
            <nav class="plans-switch" aria-label="How often you pay">
                @foreach ($page['periods'] as $period)
                    <a href="{{ route('subscriptions', ['billing' => $period['id']], false) }}"{!! $period['selected'] ? ' aria-current="true"' : '' !!}>{{ $period['label'] }}</a>
                @endforeach
            </nav>
        @endif

        <ul class="plans-list">
            @foreach ($page['plans'] as $plan)
                <li @class(['plan-card', 'plan-card--featured' => $plan['isFeatured']])>
                    @if ($plan['imageUrl'])
                        <img src="{{ $plan['imageUrl'] }}" alt="" loading="lazy">
                    @endif
                    <div class="plan-card__head">
                        <h2>{{ $plan['name'] }}</h2>
                        @if ($plan['isFeatured'])
                            <span class="plan-tag plan-tag--featured">Recommended</span>
                        @endif
                    </div>
                    @if ($plan['tagline'])
                        <p class="muted">{{ $plan['tagline'] }}</p>
                    @endif
                    @if ($plan['price'])
                        <p class="plan-card__price"><strong>{{ $plan['price']['amount'] }}</strong>{{ $plan['price']['per'] }}</p>
                        @if ($plan['price']['promotion'])
                            <p>{{ $plan['price']['promotion'] }}</p>
                        @endif
                    @endif
                    @if ($plan['perPerson'])
                        <p class="muted">{{ $plan['perPerson'] }}</p>
                    @endif
                    @if ($plan['trial'])
                        <p>{{ $plan['trial'] }}</p>
                    @endif
                    @if ($plan['description'])
                        <p>{{ $plan['description'] }}</p>
                    @endif
                    @if ($plan['features'])
                        <ul class="plan-card__features">
                            @foreach ($plan['features'] as $feature)
                                <li>{{ $feature['text'] }}@if ($feature['comingSoon']) <span class="plan-tag">Coming soon</span>@endif</li>
                            @endforeach
                        </ul>
                    @endif

                    @if ($page['isSample'])
                        <div class="plan-card__buy">
                            <button type="button" disabled>Sample plan</button>
                            @foreach ($plan['otherPrices'] as $price)
                                <p>{{ $price['label'] }}: {{ $price['amount'] }}{{ $price['per'] }}</p>
                            @endforeach
                        </div>
                    @elseif ($plan['price'])
                        {{-- `choice` is a price id, or "price id|bonus price id", so a
                             bonus only goes with the price that offers it. --}}
                        <form class="plan-card__buy" method="POST" action="{{ route('subscriptions.checkout', $plan['id'], false) }}">
                            @csrf
                            <input type="hidden" name="billing" value="{{ $page['period'] }}">
                            @foreach ([$plan['price'], ...$plan['otherPrices']] as $price)
                                <div{!! $loop->first ? '' : ' class="plan-card__other"' !!}>
                                    @unless ($loop->first)
                                        <p>{{ $price['label'] }}: <strong>{{ $price['amount'] }}</strong>{{ $price['per'] }}</p>
                                        @if ($price['promotion'])
                                            <p class="muted">{{ $price['promotion'] }}</p>
                                        @endif
                                    @endunless
                                    <button{!! $loop->first ? '' : ' class="plan-quiet"' !!} name="choice" value="{{ $price['id'] }}">Choose {{ $loop->first ? $plan['name'] : $price['label'] }}@unless ($loop->first)<span class="plans-unseen"> for {{ $plan['name'] }}</span>@endunless</button>
                                    @foreach ($price['bonuses'] as $bonus)
                                        <button class="plan-quiet" name="choice" value="{{ $price['id'] }}|{{ data_get($bonus, 'priceId') }}">Choose {{ $price['label'] }} with {{ data_get($bonus, 'freeMonths') }} {{ \Illuminate\Support\Str::plural('month', (int) data_get($bonus, 'freeMonths')) }} of {{ data_get($bonus, 'planName') }} free</button>
                                    @endforeach
                                </div>
                            @endforeach
                            <details>
                                <summary>Have a coupon code?</summary>
                                <label>Coupon code <input type="text" name="couponCode" autocomplete="off" maxlength="80"></label>
                            </details>
                        </form>
                    @endif
                </li>
            @endforeach
        </ul>

        @if ($page['comparison'] && count(array_filter($page['plans'], fn ($plan) => $plan['features'])) > 1)
            <section class="plans-compare">
                <h2 id="compare-plans">Compare plans</h2>
                <div class="plans-compare__scroll" role="region" aria-labelledby="compare-plans" tabindex="0">
                    <table>
                        <thead>
                            <tr>
                                <td></td>
                                @foreach ($page['plans'] as $plan)
                                    <th scope="col">{{ $plan['name'] }}</th>
                                @endforeach
                            </tr>
                        </thead>
                        <tbody>
                            @foreach ($page['comparison'] as $row)
                                <tr>
                                    <th scope="row">{{ $row['text'] }}</th>
                                    @foreach ($row['included'] as $at => $included)
                                        @if (in_array(['text' => $row['text'], 'comingSoon' => true], $page['plans'][$at]['features']))
                                            <td><span class="plan-tag">Coming soon</span></td>
                                            @continue
                                        @endif
                                        <td><span aria-hidden="true">{{ $included ? '✓' : '–' }}</span><span class="plans-unseen">{{ $included ? 'Yes' : 'No' }}</span></td>
                                    @endforeach
                                </tr>
                            @endforeach
                        </tbody>
                    </table>
                </div>
            </section>
        @endif
    @endif
@endsection

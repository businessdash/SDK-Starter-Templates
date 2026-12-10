@extends('layout')
@section('title', 'Plans')
@section('subnav')
    <x-store-nav :count="$cartCount" />
@endsection
@section('content')
    <h1>Plans</h1>
    @if (request('status') === 'success')
        <p class="notice">Thanks, you're subscribed.</p>
    @elseif (request('status') === 'cancelled')
        <p class="muted">Checkout cancelled. Nothing was charged.</p>
    @endif
    @if (session('subscription_error'))
        <p class="error" role="alert">{{ session('subscription_error') }}</p>
    @endif
    @forelse ($plans as $plan)
        @if ($loop->first)<ul class="grid">@endif
        <li class="card">
            @if (data_get($plan, 'imageUrl'))
                <img src="{{ data_get($plan, 'imageUrl') }}" alt="" loading="lazy">
            @endif
            <h2>{{ data_get($plan, 'name') }}</h2>
            @if (data_get($plan, 'description'))
                <p>{{ data_get($plan, 'description') }}</p>
            @endif
            @if (data_get($plan, 'trialDays'))
                <p class="muted">{{ data_get($plan, 'trialDays') }}-day free trial for new subscribers</p>
            @endif
            <form method="POST" action="{{ route('subscriptions.checkout', data_get($plan, 'id')) }}">
                @csrf
                {{-- One choice per price, and one per bonus a price comes with,
                     so a bonus can only be picked with the price that offers it. --}}
                @foreach (data_get($plan, 'prices', []) as $price)
                    @php
                        $count = (int) data_get($price, 'intervalCount', 1);
                        $per = data_get($price, 'kind') === 'one_time'
                            ? ' once'
                            : '/'.($count > 1 ? $count.' '.data_get($price, 'interval').'s' : data_get($price, 'interval'));
                    @endphp
                    <label class="choice">
                        <input type="radio" name="choice" value="{{ data_get($price, 'id') }}" @checked(data_get($price, 'isDefault'))>
                        {{ data_get($price, 'label') }}: {{ \App\Support\Money::cents(data_get($price, 'amountCents')) }}{{ $per }}
                        @if (data_get($price, 'promotion'))
                            <span class="muted">{{ data_get($price, 'promotion.description') }}</span>
                        @endif
                    </label>
                    @foreach (data_get($price, 'bonuses', []) as $bonus)
                        <label class="choice">
                            <input type="radio" name="choice" value="{{ data_get($price, 'id') }}|{{ data_get($bonus, 'priceId') }}">
                            {{ data_get($price, 'label') }} + {{ data_get($bonus, 'freeMonths') }} {{ \Illuminate\Support\Str::plural('month', (int) data_get($bonus, 'freeMonths')) }} of {{ data_get($bonus, 'planName') }} free
                        </label>
                    @endforeach
                @endforeach
                <label>
                    Coupon code
                    <input type="text" name="couponCode" autocomplete="off">
                </label>
                <button type="submit">Subscribe</button>
            </form>
        </li>
        @if ($loop->last)</ul>@endif
    @empty
        <p class="muted">No plans published yet.</p>
    @endforelse
@endsection

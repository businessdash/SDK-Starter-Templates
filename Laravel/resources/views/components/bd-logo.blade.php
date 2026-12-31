{{--
    The business's own logo, changed from the dashboard with no deploy:

        <x-bd-logo kind="company" height="32">Your Business</x-bd-logo>

    `app` is the square one, `company` the company profile's, `website` this
    site's. What's inside shows until there's a logo.
--}}
@props(['kind' => 'company', 'height' => 32])
@php
    $branding = \App\Bd\BrandLogo::branding();
    $logo = \App\Bd\BrandLogo::url($branding, $kind);
@endphp
@if ($logo)
    <img {{ $attributes->merge(['class' => 'bd-logo']) }} src="{{ $logo }}" alt="{{ \App\Bd\BrandLogo::name($branding) }}" height="{{ $height }}">
@else
    {{ $slot }}
@endif

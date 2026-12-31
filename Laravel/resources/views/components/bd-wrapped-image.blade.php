{{--
    A picture with text wrapped around it:

        <x-bd-wrapped-image src="/oven.jpg" alt="Our oven" size="half" side="right">
            <p>We bake from four in the morning…</p>
        </x-bd-wrapped-image>

    `size` is quarter, third, half, two-thirds, three-quarters or full; `side` is left, right or center. In a column
    narrower than 34rem, such as a phone, the picture is full width and the
    text goes under it. Other attributes go to the <img>.
--}}
@props(['src', 'alt', 'size' => 'half', 'side' => 'right'])
@php
    $share = ['quarter' => '25%', 'third' => '33.333%', 'two-thirds' => '66.666%', 'three-quarters' => '75%'][$size] ?? '50%';
    $width = 'width:clamp('.$share.', (34rem - 100%) * 9999, 100%)';
    $gap = 'clamp(0px, (100% - 34rem) * 9999, 1.75rem)';
    $css = 'display:block;height:auto;max-width:100%;'.match (true) {
        $size === 'full' => 'width:100%;margin:0 0 1.25rem',
        $side === 'center' => $width.';margin:0 auto 1.25rem',
        $side === 'left' => $width.';float:left;margin:0 '.$gap.' 1.25rem 0',
        default => $width.';float:right;margin:0 0 1.25rem '.$gap,
    };
@endphp
<div class="bd-wrapped-image" style="display:flow-root">
    <img {{ $attributes->merge(['loading' => 'lazy']) }} src="{{ $src }}" alt="{{ $alt }}" style="{{ $css }}">
    {{ $slot }}
</div>

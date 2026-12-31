{{--
  The post, with its forms where the author put them. `html` must come from
  PostHtml::safe, which rebuilds it from an allowlist. The source on each
  submission is the post, so the lead says which one it came from.
--}}
@props(['html', 'slug'])
@foreach (\App\Support\PostForms::split($html) as $index => $part)
    @if ($part['kind'] === 'form')
        <div class="post__form">
            <livewire:bd-form :key="'post-form-'.$index" :slug="$part['slug']" :source="'blog:'.$slug" />
        </div>
    @else
        <div class="post__body">{!! $part['html'] !!}</div>
    @endif
@endforeach

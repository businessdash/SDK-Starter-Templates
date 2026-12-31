@extends('layout')
@section('title', data_get($page, 'meta.title', str($service)->headline() . ' in ' . str($area)->headline()))
@section('content')
    <article>
        <h1>{{ data_get($page, 'heading', str($service)->headline() . ' in ' . str($area)->headline()) }}</h1>
        {{-- The body is the page's section as set up in bd.config.ts: a heading and items, or HTML. --}}
        @if (is_string($html = data_get($page, 'html') ?? data_get($page, 'body')))
            <div>{!! \App\Support\PostHtml::safe($html) !!}</div>
        @endif
        @foreach ((array) data_get($page, 'body.items', []) as $item)
            <section>
                @if ($name = data_get($item, 'type') ?? data_get($item, 'title'))
                    <h2>{{ $name }}</h2>
                @endif
                @if ($about = data_get($item, 'description'))
                    <p>{{ $about }}</p>
                @endif
            </section>
        @endforeach
    </article>
@endsection

@push('head')
    @if ($description = data_get($page, 'meta.description'))
        <meta name="description" content="{{ $description }}">
    @endif
@endpush

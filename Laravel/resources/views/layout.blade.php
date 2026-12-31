{{--
    Page shell. Two BD-specific things live here:

    1. The setup banner — shown until BD_SITE_ID is set, so a fresh clone
       tells you what to do instead of rendering a mysteriously empty site.
       Locally, a PHP with known security holes gets one too (never in
       production, where it would tell attackers; it's logged there).
    2. The analytics island, loaded from esm.sh as an ES module, which
       records page views. Forms and quizzes are drawn on this server
       (App\Livewire\BdForm and BdQuiz), so this starter still needs no
       bundler and no npm at runtime.

    The island is pinned to an exact SDK version on purpose. A CDN import
    has no lockfile, so `@latest` would silently roll this page forward on
    someone else's release. Bump it deliberately, alongside package.json.
--}}
<!DOCTYPE html>
<html lang="en">
<head>
    <meta charset="utf-8">
    <meta name="viewport" content="width=device-width, initial-scale=1">
    {{-- The shop and blog elements send this with their POSTs (X-CSRF-Token). --}}
    <meta name="csrf-token" content="{{ csrf_token() }}">
    <title>@yield('title', config('app.name'))</title>
    <link rel="stylesheet" href="/styles.css">
    @stack('head')
</head>
<body>
    @if (app()->environment('local') && ($phpProblem = \App\Support\PhpSecurity::problem()))
        <div class="banner banner-setup" role="alert">
            <strong>Update PHP.</strong> {{ $phpProblem }}
            See <code>README.md</code>, “PHP version”.
        </div>
    @endif
    @unless (\App\Bd\Bd::configured())
        <div class="banner banner-setup">
            <strong>Not connected to BD.</strong>
            Copy <code>.env.example</code> to <code>.env</code> and set
            <code>BD_SITE_ID</code> + <code>BD_API_KEY</code>.
            Every section below is rendering its local fallback.
            <a href="{{ \App\Bd\Bd::host() }}/login?returnTo=/dashboard/settings/web-content">
                Open the setup wizard →
            </a>
        </div>
    @endunless

    <header class="site-header">
        <a class="brand" href="{{ route('home') }}"><x-bd-logo>{{ config('app.name') }}</x-bd-logo></a>
        <nav>
            <a href="{{ route('store') }}">Store</a>
            <a href="{{ route('services') }}">Services</a>
            <a href="{{ route('blog') }}">Blog</a>
            <a href="{{ route('reviews') }}">Reviews</a>
            <a href="{{ route('todos') }}">Todos</a>
            <a href="{{ route('quiz') }}">Quiz</a>
            <a href="{{ route('portal') }}">My account</a>
        </nav>
    </header>

    {{-- The store bar (Products, Plans, Wishlist, Compare, Cart) on store and plan pages. --}}
    @yield('subnav')

    <main class="@yield('main_class')">
        @if (session('subscribe_status'))
            <p class="notice">{{ session('subscribe_status') }}</p>
        @endif
        @if (session('cart_error'))
            <p class="notice notice-error">{{ session('cart_error') }}</p>
        @endif

        @yield('content')
    </main>

    <footer class="site-footer">
        <form method="POST" action="{{ route('subscribe') }}" class="subscribe">
            @csrf
            <label for="subscribe-email">Get updates</label>
            <input id="subscribe-email" type="email" name="email" required placeholder="you@example.com">
            <button type="submit">Subscribe</button>
        </form>
        <p class="muted">Powered by BusinessDash</p>
    </footer>

    {{-- Records this page view and the time spent on it; it needs the publishable key. --}}
    @if (\App\Bd\Bd::configured() && config('bd.publishable_key'))
        <script type="module">
            import { initBdAnalytics } from "https://esm.sh/@businessdash/sdk@1.2.2/analytics-core";
            initBdAnalytics({
                siteId: @json(config('bd.site_id')),
                baseUrl: @json(rtrim(config('bd.host'), '/') . '/api/package/v1'),
                apiKey: @json(config('bd.publishable_key')),
            });
        </script>
    @endif

    @stack('scripts')
</body>
</html>

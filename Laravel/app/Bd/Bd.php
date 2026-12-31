<?php

namespace App\Bd;

use Illuminate\Http\Client\ConnectionException;
use Illuminate\Support\Facades\Cache;

/**
 * The app-facing entry point. Controllers talk to this, not to Client.
 *
 * Three jobs:
 *  - hand out a memoised Client (or null when BD isn't configured yet)
 *  - cache reads under the tags the revalidate webhook busts
 *  - turn an access-gate rejection into "render the local fallback"
 *
 * The null-client path matters more than it looks: every section falls back
 * to local content, so `git clone && php artisan serve` renders a complete
 * site with no credentials at all. That is what makes this a starter rather
 * than a demo you can't run.
 */
class Bd
{
    private static ?Client $client = null;

    private static bool $resolved = false;

    public static function client(): ?Client
    {
        if (! self::$resolved) {
            self::$client = Client::fromConfig();
            self::$resolved = true;
        }

        return self::$client;
    }

    /** True once a site id is present — drives the "not connected" banner. */
    public static function configured(): bool
    {
        return (bool) config('bd.site_id');
    }

    public static function auth(): ?Auth
    {
        return Auth::fromConfig(self::client());
    }

    /** Host root for dashboard deep links. */
    public static function host(): string
    {
        return config('bd.host');
    }

    /**
     * Read through the cache, tagged so the publish webhook can drop exactly
     * what changed. Falls back to `$default` on ANY failure — an expired plan,
     * a network blip, or BD simply not being configured. A marketing site
     * must not 500 because a CMS read failed.
     *
     * @template T
     *
     * @param  array<int, string>  $tags
     * @param  callable(Client): T  $read
     * @param  T  $default
     * @return T
     */
    public static function remember(string $key, array $tags, callable $read, mixed $default = null): mixed
    {
        $client = self::client();
        if (! $client) {
            return $default;
        }

        $store = Cache::supportsTags() ? Cache::tags($tags) : Cache::store();

        try {
            return $store->remember(
                'bd:'.$key,
                config('bd.cache_ttl'),
                static fn () => $read($client),
            );
        } catch (BdAccessRejectedException|BdApiException|ConnectionException $e) {
            report($e);

            return $default;
        }
    }

    /**
     * Uncached read with the same swallow-and-fall-back contract. For
     * anything per-visitor — cart, portal — where caching would leak one
     * customer's data to the next.
     *
     * @template T
     *
     * @param  callable(Client): T  $read
     * @param  T  $default
     * @return T
     */
    public static function attempt(callable $read, mixed $default = null): mixed
    {
        $client = self::client();
        if (! $client) {
            return $default;
        }

        try {
            return $read($client);
        } catch (BdAccessRejectedException|BdApiException|ConnectionException $e) {
            report($e);

            return $default;
        }
    }

    /**
     * Whether to show the signed-in customer something kept for paying ones:
     *
     *     $access = Bd::paywall('pro');
     *     if (! $access->allowed) return redirect($access->href);
     *
     * `$name` is a plan's key or id, or an unlock's name; null means any plan.
     * For a whole route use `->middleware('paywall:pro')`, for part of a page
     * `@paywall('pro') … @else … @endpaywall`. See Paywall.
     *
     * @param  string|null  $session  the customer's token; this request's cookie when null
     * @param  string|null  $returnTo  where sign-in comes back to; this page when null
     * @param  bool  $fresh  ask again even if the answer was yes in the last five minutes
     */
    public static function paywall(
        ?string $name = null,
        ?string $session = null,
        ?string $returnTo = null,
        ?string $organizationId = null,
        bool $fresh = false,
    ): PaywallAccess {
        return Paywall::check($name, $session, $returnTo, $organizationId, $fresh);
    }

    /** True when the failure means the org's site is suspended or lapsed. */
    public static function isUnavailable(\Throwable $e): bool
    {
        return $e instanceof BdAccessRejectedException
            && in_array($e->reason, ['payment_required', 'service_suspended'], true);
    }

    /** @param array<int, string> $tags */
    public static function forget(array $tags): void
    {
        if (Cache::supportsTags()) {
            Cache::tags($tags)->flush();
        } else {
            Cache::flush();
        }
    }
}

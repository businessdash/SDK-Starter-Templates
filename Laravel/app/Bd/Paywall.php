<?php

namespace App\Bd;

use Illuminate\Support\Facades\Cache;

/**
 * Keeping a page, or part of one, for customers who've paid. Business Dash
 * decides; this asks, on the server, and `Bd::paywall()` is the way in.
 *
 * A yes is kept for five minutes so pages don't ask every time. A no never is:
 * someone who has just paid gets in on their next page, without signing out.
 */
final class Paywall
{
    public const KEEP_SECONDS = 300;

    private const LET_IN_BY = ['plan', 'unlock', 'staff'];

    public static function check(
        ?string $name = null,
        ?string $session = null,
        ?string $returnTo = null,
        ?string $organizationId = null,
        bool $fresh = false,
    ): PaywallAccess {
        $request = request();
        $session ??= $request->cookie(config('bd.session_cookie'));
        $returnTo ??= $request->isMethod('GET') ? $request->getRequestUri() : null;
        if (! is_string($session) || $session === '') {
            return self::closed('sign_in', $returnTo);
        }
        $client = Bd::client();
        if (! $client) {
            return self::closed('unavailable', $returnTo);
        }

        // Names the site and the customer, so nobody gets another's answer.
        // Hashed: the token must not be readable in a cache on disk or shared.
        $key = 'bd:paywall:'.hash('sha256', json_encode([
            config('bd.host'), $client->siteId(), $organizationId, $session, $name,
        ], JSON_INVALID_UTF8_SUBSTITUTE));

        // Asked twice on one page (a menu and the page): one call.
        $asked = $request->attributes->get($key);
        $reason = $fresh ? null : ($asked ?? self::kept($key));
        if ($reason === null) {
            $reason = self::ask($client, $session, $organizationId, $name);
            self::keep($key, $reason);
        }
        $request->attributes->set($key, $reason);

        return in_array($reason, self::LET_IN_BY, true)
            ? new PaywallAccess(true, $reason)
            : self::closed($reason, $returnTo);
    }

    private static function ask(Client $client, string $session, ?string $organizationId, ?string $name): string
    {
        try {
            $answer = $client->portal($session, $organizationId)->paywall($name);
        } catch (BdApiException $e) {
            // A session that has expired is a visitor who has to sign in again.
            if ($e->status === 401) {
                return 'sign_in';
            }
            report($e);

            return 'unavailable';
        } catch (\Throwable $e) {
            report($e);

            return 'unavailable';
        }

        return match ($answer['allowed'] ?? null) {
            true => in_array($answer['reason'] ?? null, self::LET_IN_BY, true) ? $answer['reason'] : 'plan',
            false => 'upgrade',
            default => 'unavailable',
        };
    }

    /** The kept yes. A cache that's down only means asking again. */
    private static function kept(string $key): ?string
    {
        try {
            $reason = Cache::get($key);
        } catch (\Throwable $e) {
            report($e);

            return null;
        }

        return in_array($reason, self::LET_IN_BY, true) ? $reason : null;
    }

    private static function keep(string $key, string $reason): void
    {
        try {
            in_array($reason, self::LET_IN_BY, true)
                ? Cache::put($key, $reason, self::KEEP_SECONDS)
                : Cache::forget($key);
        } catch (\Throwable $e) {
            report($e);
        }
    }

    private static function closed(string $reason, ?string $returnTo): PaywallAccess
    {
        if ($reason !== 'sign_in') {
            return new PaywallAccess(false, $reason, config('bd.plans_path', '/subscriptions'));
        }
        $signIn = config('bd.sign_in_path', '/my-account');
        $back = SignInCore::safeNext($returnTo);

        return new PaywallAccess(false, $reason, $back === null
            ? $signIn
            : $signIn.(str_contains($signIn, '?') ? '&' : '?').'next='.rawurlencode($back));
    }
}

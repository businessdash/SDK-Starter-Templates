<?php

namespace App\Bd;

/**
 * Beta sign-up: a beta, early access list or waitlist the business runs from
 * its dashboard (Support → Betas & waitlists).
 *
 *     $answer = Access::program(Bd::client(), 'my-beta', $request->cookie(config('bd.session_cookie')));
 *     $answer->body['program']['name'];
 *     $answer->body['standing']['status'] ?? null;   // none, pending, approved, declined; null signed out
 *
 *     Access::apply(Bd::client(), 'my-beta', $session, ['role' => 'tester', 'note' => 'Hello']);
 *
 * `/api/bd-auth/access/{program}` (BdAccessController) is the same for pages
 * and apps that ask as JSON.
 */
final class Access
{
    public const UNAVAILABLE = 'This isn\'t available just now. Try again in a minute.';

    /** What an application may carry; anything else is left out. */
    private const FIELDS = ['role', 'note', 'source', 'device', 'locale'];

    /** The program, and where the customer stands. An expired session reads as signed out. */
    public static function program(?Client $client, string $program, ?string $session = null): CustomerAnswer
    {
        $answer = self::send($client, 'GET', $program, $session);

        return $session && $answer->status === 401 ? self::send($client, 'GET', $program, null) : $answer;
    }

    /**
     * Apply for the signed-in customer. Asking twice is harmless: it answers
     * with the first request.
     *
     * @param  array<string, mixed>  $input  role, note, source, device, locale
     */
    public static function apply(?Client $client, string $program, ?string $session, array $input = []): CustomerAnswer
    {
        if (! $session) {
            return CustomerAnswer::refused(401, 'session_required', 'Sign in before applying.');
        }

        return self::send($client, 'POST', $program, $session, array_filter(
            array_intersect_key($input, array_flip(self::FIELDS)),
            static fn ($value) => is_string($value) && $value !== '',
        ));
    }

    /** @param  array<string, string>|null  $body */
    private static function send(?Client $client, string $method, string $program, ?string $session, ?array $body = null): CustomerAnswer
    {
        if (! $client) {
            return CustomerAnswer::refused(503, 'unavailable', self::UNAVAILABLE);
        }
        try {
            $response = $client->once(
                $method,
                'auth/access/'.rawurlencode($program),
                $method === 'POST' ? ($body ?: new \stdClass) : null,
                $session ? ['x-bd-session' => $session] : [],
            );
        } catch (\Throwable) {
            return CustomerAnswer::refused(502, 'unavailable', self::UNAVAILABLE);
        }
        $reply = $response->json();
        $reply = is_array($reply) ? $reply : [];

        return $response->failed() || ! is_array($reply['program'] ?? null)
            ? CustomerAuth::refusal($response->status(), $reply, self::UNAVAILABLE)
            : CustomerAnswer::answered($reply);
    }
}

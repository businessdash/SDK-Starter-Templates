<?php

namespace App\Bd;

/** The paywall's answer. Not allowed means closed, whatever the reason. */
final class PaywallAccess
{
    /**
     * @param  string  $reason  let in by `plan`, `unlock` or `staff`; kept out by `sign_in`
     *                          (nobody is signed in), `upgrade` (no such plan) or
     *                          `unavailable` (Business Dash couldn't say)
     * @param  string|null  $href  where they can do something about it: sign-in, or the plans page
     */
    public function __construct(
        public readonly bool $allowed,
        public readonly string $reason,
        public readonly ?string $href = null,
    ) {}
}

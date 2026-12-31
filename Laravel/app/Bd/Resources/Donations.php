<?php

namespace App\Bd\Resources;

use App\Bd\Client;

/**
 * One-time and monthly gifts, paid on the org's own Stripe account.
 *
 * `page()` returns the giving page — presets, which frequencies are offered,
 * the minimum, and the tax statement the receipt will carry. `startCheckout()`
 * returns a Stripe Checkout URL; redirect to it with a 303.
 *
 * The gift is recorded, the donor added as a contact and the receipt emailed
 * by BusinessDash once Stripe confirms — nothing to call after the redirect.
 * Needs a key holding `donations:give`.
 */
class Donations
{
    public function __construct(private readonly Client $client) {}

    /**
     * The giving page. Check `unavailable` (null when gifts can be taken)
     * before showing a form. Amounts are integer cents.
     *
     * @return array<string, mixed>
     */
    public function page(): array
    {
        return $this->client->get('donations');
    }

    /**
     * Start a gift.
     *
     * `$input` keys: `amountCents` (int, before any covered fee), `frequency`
     * (`one_time` | `monthly`), `donor` (`['name' => …, 'email' => …]`), and
     * optionally `coverFees` (bool), `message`, `successUrl`, `cancelUrl`.
     * Return URLs must be on one of the org's verified domains; omit both to
     * use the hosted give page.
     *
     * Throws BdApiException 409 (`donations_unavailable`) when giving is off
     * or payments aren't ready, and 400 when the amount, frequency or a return
     * URL isn't allowed.
     *
     * @param  array<string, mixed>  $input
     * @return array<string, mixed> url, frequency, amountCents, coveredFeeCents, totalAmountCents, currency
     */
    public function startCheckout(array $input): array
    {
        return $this->client->post('donations/checkout', $input);
    }

    /**
     * The donor's monthly gifts with this org, live ones first.
     *
     * `$donor` is `['manageToken' => …]` (the `bd_donor_token` query
     * parameter on the private link BusinessDash emails the donor) or
     * `['sessionToken' => …]` for a signed-in customer, matched by their
     * account's email. Each gift: id, status (`active` | `paused` |
     * `past_due` | `ended`), amountCents, coveredFeeCents, totalAmountCents,
     * currency, nextGiftAt, pause (`since`, `resumesOn`), startedAt, endedAt.
     * Throws BdApiException 401 (`link_expired` / `signed_out`).
     *
     * @param  array{manageToken?: string, sessionToken?: string}  $donor
     * @return list<array<string, mixed>>
     */
    public function recurringGifts(array $donor): array
    {
        return $this->client->get('donations/recurring', [], self::donorHeaders($donor))['gifts'] ?? [];
    }

    /**
     * Email the donor a private link to manage their gifts, valid 24 hours.
     * Succeeds whether or not the address gives, so it can't reveal who
     * does. `$manageUrl` (on a verified domain) sends them to your page with
     * `?bd_donor_token=…`; null uses the hosted page.
     */
    public function requestManageLink(string $email, ?string $manageUrl = null): void
    {
        $this->client->post('donations/recurring/manage-link', array_filter(
            ['email' => $email, 'manageUrl' => $manageUrl],
            fn ($v) => $v !== null,
        ));
    }

    /**
     * Pause a gift: `$months` 1, 2 or 3 skips that many gifts and restarts on
     * its own (the donor is emailed a few days before); null pauses until
     * resumed. Nothing is charged while paused.
     *
     * @param  array{manageToken?: string, sessionToken?: string}  $donor
     * @return array<string, mixed>
     */
    public function pause(array $donor, string $giftId, ?int $months): array
    {
        if ($months !== null && ($months < 1 || $months > 3)) {
            throw new \InvalidArgumentException('months must be 1, 2, 3 or null');
        }

        // `months: null` is sent on purpose: it means "until resumed".
        return $this->client->post(
            'donations/recurring/'.rawurlencode($giftId).'/pause',
            ['months' => $months],
            self::donorHeaders($donor),
        );
    }

    /**
     * Restart a paused gift now; the next one goes out on its usual day.
     *
     * @param  array{manageToken?: string, sessionToken?: string}  $donor
     * @return array<string, mixed>
     */
    public function resume(array $donor, string $giftId): array
    {
        return $this->client->post('donations/recurring/'.rawurlencode($giftId).'/resume', null, self::donorHeaders($donor));
    }

    /**
     * Change the monthly gift (before any covered fee). It applies from the
     * next gift; nothing is charged or prorated now. 400 outside the page's
     * limits.
     *
     * @param  array{manageToken?: string, sessionToken?: string}  $donor
     * @return array<string, mixed>
     */
    public function changeAmount(array $donor, string $giftId, int $amountCents, bool $coverFees = false): array
    {
        return $this->client->post(
            'donations/recurring/'.rawurlencode($giftId).'/amount',
            ['amountCents' => $amountCents, 'coverFees' => $coverFees],
            self::donorHeaders($donor),
        );
    }

    /**
     * End a gift now: nothing more is charged.
     *
     * @param  array{manageToken?: string, sessionToken?: string}  $donor
     * @return array<string, mixed>
     */
    public function end(array $donor, string $giftId): array
    {
        return $this->client->post('donations/recurring/'.rawurlencode($giftId).'/end', null, self::donorHeaders($donor));
    }

    /**
     * @param  array{manageToken?: string, sessionToken?: string}  $donor
     * @return array<string, string>
     */
    private static function donorHeaders(array $donor): array
    {
        if (isset($donor['manageToken'])) {
            return ['x-bd-donor-token' => $donor['manageToken']];
        }
        if (isset($donor['sessionToken'])) {
            return ['x-bd-session' => $donor['sessionToken']];
        }
        throw new \InvalidArgumentException('Pass manageToken or sessionToken.');
    }

    /**
     * What "cover the fees" adds to a gift — the same cents the checkout
     * charges. Pass the page's `coverFee` array.
     *
     * `ceil((amount + fixedCents) * 10000 / (10000 - rateBps)) - amount`.
     *
     * @param  array{rateBps: int, fixedCents: int}  $coverFee
     */
    public static function coverFeeCents(int $amountCents, array $coverFee): int
    {
        $rate = (int) $coverFee['rateBps'];
        if ($amountCents <= 0 || $rate >= 10000) {
            return 0;
        }
        $gross = (int) ceil((($amountCents + (int) $coverFee['fixedCents']) * 10000) / (10000 - $rate));

        return $gross - $amountCents;
    }
}

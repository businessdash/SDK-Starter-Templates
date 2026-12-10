<?php

namespace App\Bd\Resources;

use App\Bd\Client;

/** Subscription plans + the Stripe checkout hand-off for one. */
class Subscriptions
{
    public function __construct(private readonly Client $client) {}

    /** @return array<string, mixed> */
    public function list(): array
    {
        return $this->client->get('subscriptions');
    }

    /** @return array<string, mixed> */
    public function get(string $id): array
    {
        return $this->client->get('subscriptions/'.rawurlencode($id));
    }

    /**
     * Every plan for sale with all its ways to pay: `prices` (monthly, annual,
     * lifetime...), each price's `bonuses` and `promotion`, `trialDays` and
     * `planGroup`.
     *
     * @return array<string, mixed>
     */
    public function plans(): array
    {
        return $this->client->get('subscriptions', ['include' => 'prices']);
    }

    /**
     * Start checkout for the signed-in customer. BusinessDash refuses one
     * without their session token (401 `auth_required`): a plan belongs to a
     * person.
     *
     * @param  array<string, mixed>  $input  successUrl / cancelUrl / customerEmail
     *                                       / priceId / bonusPriceId / couponCode
     * @return array<string, mixed>
     */
    public function checkout(string $id, array $input, string $sessionToken): array
    {
        return $this->client->post(
            'subscriptions/'.rawurlencode($id).'/checkout',
            $input,
            ['X-BD-Session-Token' => $sessionToken],
        );
    }
}

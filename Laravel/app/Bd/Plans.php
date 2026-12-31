<?php

namespace App\Bd;

use Illuminate\Support\Arr;

/**
 * What the plans page shows: each plan's price for monthly or yearly, its other
 * ways to pay, what it includes, and made-up plans until the first real one is
 * published. The SDK's `planPage` in PHP, checked against it by
 * tests/Unit/PlansTest.php.
 */
final class Plans
{
    private const PRO = ['10 users', 'Core features', 'Advanced reports', 'Priority support'];

    /** id, name, tagline, description, trial days, features, prices ([id, label, interval, cents]). */
    private const SAMPLES = [
        ['starter', 'Starter', 'For trying things out', 'The essentials for one person getting set up.', null,
            ['1 user', 'Core features', 'Email support'],
            [['starter-month', 'Monthly', 'month', 1900], ['starter-year', 'Annual', 'year', 19000]]],
        ['pro', 'Pro', 'For growing teams', 'More room, more people and faster help.', 14, self::PRO,
            [['pro-month', 'Monthly', 'month', 4900], ['pro-year', 'Annual', 'year', 49000]]],
        ['lifetime', 'Lifetime', 'Pay once, keep it', 'Everything in Pro with a single payment.', null, self::PRO,
            [['lifetime-once', 'Lifetime', null, 99900]]],
    ];

    /**
     * The plans for sale. Empty when none are published or the site has no keys
     * yet; null when Business Dash didn't answer, which the page has to say:
     * made-up prices must never stand in for real ones.
     *
     * @return list<array<string, mixed>>|null
     */
    public static function published(): ?array
    {
        if (! Bd::client()) {
            return [];
        }
        $none = false;
        try {
            $plans = Bd::remember('subscriptions:plans:v2', ['bd:subscriptions'], static function (Client $bd) use (&$none) {
                $items = $bd->subscriptions()->plans()['items'] ?? null;
                if (! is_array($items)) {
                    throw new BdApiException(status: 502, path: 'subscriptions', message: 'The plans came back unreadable.', body: []);
                }
                $none = $items === [];

                // "No plans" isn't kept, so the first one published shows straight away.
                return $none ? null : $items;
            });
        } catch (\Throwable $e) {
            report($e);

            return null;
        }

        return $none ? [] : $plans;
    }

    /**
     * @param  list<array<string, mixed>>  $published
     * @param  mixed  $period  straight from the address bar; anything but "year" is monthly
     * @return array{plans: list<array<string, mixed>>, isSample: bool, period: string, periods: list<array<string, mixed>>, comparison: list<array<string, mixed>>}
     */
    public static function page(array $published, mixed $period = null): array
    {
        $isSample = $published === [];
        $source = $isSample ? self::samples() : $published;
        $prices = array_merge(...array_map(static fn ($plan) => $plan['prices'] ?? [], array_values($source)));
        $has = static fn (string $every) => collect($prices)->contains(static fn ($price) => self::isEvery($price, $every));
        $switches = $has('month') && $has('year');
        $period = $switches && $period === 'year' ? 'year' : 'month';

        $plans = array_map(static fn ($plan) => self::plan($plan, $period, $switches), array_values($source));
        $texts = array_values(array_unique(array_merge(...array_map(
            static fn ($plan) => array_column($plan['features'], 'text'),
            $plans,
        ))));

        return [
            'plans' => $plans,
            'isSample' => $isSample,
            'period' => $period,
            'periods' => $switches ? [
                ['id' => 'month', 'label' => 'Monthly', 'selected' => $period === 'month'],
                ['id' => 'year', 'label' => 'Yearly', 'selected' => $period === 'year'],
            ] : [],
            'comparison' => array_map(static fn ($text) => [
                'text' => $text,
                'included' => array_map(
                    static fn ($plan) => in_array($text, array_column($plan['features'], 'text'), true),
                    $plans,
                ),
            ], $texts),
        ];
    }

    /**
     * @param  array<string, mixed>  $plan
     * @return array<string, mixed>
     */
    private static function plan(array $plan, string $period, bool $switches): array
    {
        $prices = array_values($plan['prices'] ?? []);
        $shown = Arr::first($prices, static fn ($price) => self::isEvery($price, $period))
            ?? Arr::first($prices, static fn ($price) => ($price['isDefault'] ?? false) === true)
            ?? $prices[0] ?? null;
        $others = array_filter($prices, static fn ($price) => $price !== $shown
            && ! ($switches && (self::isEvery($price, 'month') || self::isEvery($price, 'year'))));

        $unit = $plan['perUnit'] ?? null;
        $perPerson = null;
        if ($unit && $shown) {
            $perPerson = (($unit['basis'] ?? null) === 'added' ? 'plus ' : '')
                .self::money((int) $unit['amountCents'], $shown['currency'] ?? 'USD')." per {$unit['name']}"
                .(($unit['minimum'] ?? 1) > 1 ? ", at least {$unit['minimum']}" : '');
        }

        return [
            'id' => $plan['id'],
            'name' => $plan['name'],
            'tagline' => $plan['tagline'] ?? null,
            'description' => $plan['description'] ?? null,
            'imageUrl' => $plan['imageUrl'] ?? null,
            'isFeatured' => ($plan['isFeatured'] ?? false) === true,
            'trial' => ($plan['trialDays'] ?? 0) ? "{$plan['trialDays']}-day free trial" : null,
            'perPerson' => $perPerson,
            'price' => $shown ? self::price($shown) : null,
            'otherPrices' => array_values(array_map(self::price(...), $others)),
            'features' => ($plan['features'] ?? []) ?: array_map(
                static fn ($text) => ['text' => $text, 'comingSoon' => false],
                $plan['highlights'] ?? [],
            ),
        ];
    }

    /**
     * @param  array<string, mixed>  $price
     * @return array<string, mixed> `bonuses`: free months of another plan this price comes with
     */
    private static function price(array $price): array
    {
        $count = (int) ($price['intervalCount'] ?? 1);
        $interval = $price['interval'] ?? '';

        return [
            'id' => $price['id'],
            'label' => $price['label'],
            'amount' => self::money((int) $price['amountCents'], $price['currency'] ?? 'USD'),
            'per' => match (true) {
                $price['kind'] === 'one_time' => ' once',
                $count > 1 => "/{$count} {$interval}s",
                default => "/{$interval}",
            },
            'promotion' => $price['promotion']['description'] ?? null,
            'bonuses' => $price['bonuses'] ?? [],
        ];
    }

    /** @param array<string, mixed> $price */
    private static function isEvery(array $price, string $period): bool
    {
        return ($price['kind'] ?? null) === 'recurring'
            && ($price['interval'] ?? null) === $period
            && ($price['intervalCount'] ?? 1) === 1;
    }

    /** ext-intl isn't on every PHP build, so the amounts are written here. */
    private static function money(int $cents, string $currency): string
    {
        $currency = strtoupper($currency);
        $decimals = in_array($currency, ['JPY', 'KRW', 'VND', 'CLP'], true) ? 0 : 2;
        $symbol = ['USD' => '$', 'EUR' => '€', 'GBP' => '£', 'CAD' => 'CA$', 'AUD' => 'A$', 'NZD' => 'NZ$', 'MXN' => 'MX$', 'JPY' => '¥'][$currency]
            ?? "{$currency}\u{A0}";

        return $symbol.number_format($cents / 100, $decimals);
    }

    /** @return list<array<string, mixed>> */
    private static function samples(): array
    {
        return array_map(static fn ($sample) => [
            'id' => "sample-{$sample[0]}",
            'name' => $sample[1],
            'tagline' => $sample[2],
            'description' => $sample[3],
            'trialDays' => $sample[4],
            'isFeatured' => $sample[0] === 'pro',
            'features' => array_map(static fn ($text) => ['text' => $text, 'comingSoon' => false], $sample[5]),
            'prices' => array_map(static fn ($price) => [
                'id' => "sample-{$price[0]}",
                'label' => $price[1],
                'kind' => $price[2] ? 'recurring' : 'one_time',
                'interval' => $price[2],
                'intervalCount' => 1,
                'amountCents' => $price[3],
                'currency' => 'USD',
                'isDefault' => $price[2] !== 'year',
            ], $sample[6]),
        ], self::SAMPLES);
    }
}

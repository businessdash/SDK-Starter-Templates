<?php

namespace Tests\Unit;

use App\Bd\Plans;
use PHPUnit\Framework\TestCase;

/** Replays plans-parity.json: what the SDK's `planPage` shows for the same plans. */
final class PlansTest extends TestCase
{
    public function test_it_shows_what_the_sdk_shows(): void
    {
        $fixture = json_decode((string) file_get_contents(__DIR__.'/../Fixtures/plans-parity.json'), true);
        $this->assertNotEmpty($fixture['cases']);
        foreach ($fixture['cases'] as $case) {
            $page = Plans::page($case['items'], $case['period']);
            foreach ($page['plans'] as &$plan) {
                // Only this starter offers a price's bonus months.
                unset($plan['price']['bonuses']);
                foreach ($plan['otherPrices'] as &$price) {
                    unset($price['bonuses']);
                }
                unset($price);
            }
            unset($plan);
            $this->assertEquals($case['page'], $page, $case['name']);
        }
    }

    public function test_an_odd_period_is_monthly(): void
    {
        $this->assertSame('month', Plans::page([], ['year'])['period']);
    }
}

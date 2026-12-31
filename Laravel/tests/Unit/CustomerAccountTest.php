<?php

namespace Tests\Unit;

use App\Support\CustomerAccount;
use PHPUnit\Framework\TestCase;

/** What /my-account says, the same as the other BD starters. */
final class CustomerAccountTest extends TestCase
{
    private static function plan(array $over = [], ?string $result = null): ?array
    {
        return CustomerAccount::plan(['subscription' => [
            'hasAccess' => true, 'status' => 'active', 'type' => 'monthly_subscribed',
            'cancelledButActive' => false, 'expiresAt' => '2026-09-03T10:00:00.000Z',
            'plan' => ['name' => 'Gold'], ...$over,
        ]], $result);
    }

    public function test_an_active_plan_says_when_it_renews(): void
    {
        $this->assertSame(['Gold', 'Active', 'Renews Sep 3, 2026.', 'cancel', 'Cancel plan'], self::said(self::plan()));
        $this->assertSame('Renews automatically.', self::plan(['expiresAt' => null])['text']);
        $this->assertSame('Subscription', self::plan(['plan' => null])['name']);
    }

    public function test_a_cancelled_plan_runs_to_its_date_and_can_be_kept(): void
    {
        $this->assertSame(
            ['Gold', 'Cancelled', "It won't renew. You keep everything until Sep 3, 2026.", 'resume', 'Keep my plan'],
            self::said(self::plan(['status' => 'cancelled', 'cancelledButActive' => true])),
        );
        $this->assertSame("It won't renew. You keep everything.", self::plan(['cancelledButActive' => true, 'expiresAt' => null])['text']);
    }

    public function test_the_last_change_wins_over_the_stored_answer(): void
    {
        $this->assertSame('resume', self::plan([], 'cancelled')['intent']);
        $this->assertSame('cancel', self::plan(['cancelledButActive' => true], 'resumed')['intent']);
        $this->assertSame('cancel', self::plan([], 'error')['intent']);
    }

    public function test_a_lifetime_plan_has_nothing_to_cancel(): void
    {
        $this->assertSame(['Gold', 'Active', 'Yours for good. Nothing renews.', null, null], self::said(self::plan(['type' => 'lifetime'])));
    }

    public function test_access_decides_not_status(): void
    {
        $this->assertNull(self::plan(['hasAccess' => false]));
        $this->assertNull(CustomerAccount::plan(['subscription' => null]));
        $this->assertNull(CustomerAccount::plan(null));
    }

    public function test_the_plan_section_shows_only_with_something_to_say(): void
    {
        $offers = ['subscription' => null, 'offerings' => [['id' => 'p']]];
        $this->assertSame(['plan' => null, 'none' => true, 'offers' => true, 'failed' => false], CustomerAccount::planSection($offers));
        $this->assertNull(CustomerAccount::planSection(['subscription' => null, 'offerings' => []]));
        $this->assertNull(CustomerAccount::planSection(null));
        $held = CustomerAccount::planSection(['subscription' => ['hasAccess' => true], 'offerings' => []]);
        $this->assertSame('Subscription', $held['plan']['name']);
        // The change failed and the plan couldn't be read either: no claim about it.
        $this->assertSame(['plan' => null, 'none' => false, 'offers' => false, 'failed' => true], CustomerAccount::planSection(null, 'error'));
    }

    public function test_jobs_are_current_until_completed(): void
    {
        $work = CustomerAccount::work(['unlinked' => false, 'jobs' => [
            ['id' => 'a', 'name' => ' ', 'status' => 'in_progress', 'startDate' => '2026-09-03', 'dueDate' => '2026-09-10T00:00:00Z', 'statusCompletedAt' => null],
            ['id' => 'b', 'name' => 'Boiler', 'status' => 'done', 'startDate' => '2026-08-01', 'dueDate' => '2026-08-02', 'statusCompletedAt' => '2026-08-04T09:00:00Z'],
        ]]);
        $this->assertSame([['id' => 'a', 'name' => 'Service job', 'completed' => false, 'badge' => 'In progress', 'line' => 'In Progress · Started Sep 3, 2026 · Due Sep 10, 2026']], $work['current']);
        $this->assertSame([['id' => 'b', 'name' => 'Boiler', 'completed' => true, 'badge' => 'Completed', 'line' => 'Done · Completed Aug 4, 2026']], $work['past']);
        $this->assertNull(CustomerAccount::work(null));
        $this->assertTrue(CustomerAccount::work(['unlinked' => true])['unlinked']);
    }

    public function test_a_review_carries_its_job(): void
    {
        $id = '11111111-2222-4333-8444-555555555555';
        $this->assertSame(['rating' => 4, 'body' => 'Good', 'jobId' => $id], CustomerAccount::review(['rating' => '4', 'body' => ' Good ', 'jobId' => $id])['review']);
        $this->assertArrayNotHasKey('jobId', CustomerAccount::review(['rating' => '5', 'body' => 'Good'])['review']);
        $this->assertFalse(CustomerAccount::review(['rating' => '5', 'body' => 'Good', 'jobId' => '../x'])['ok']);
        $this->assertFalse(CustomerAccount::review(['rating' => '5', 'body' => ' ', 'jobId' => $id])['ok']);
    }

    private static function said(array $plan): array
    {
        return [$plan['name'], $plan['badge'], $plan['text'], $plan['intent'], $plan['button']];
    }
}

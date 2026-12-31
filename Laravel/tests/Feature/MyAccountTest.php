<?php

namespace Tests\Feature;

use App\Support\CustomerAccount;
use Illuminate\Contracts\Console\Kernel;
use Illuminate\Foundation\Testing\TestCase;
use Illuminate\Http\Client\Request;
use Illuminate\Support\Facades\Http;

/** /my-account against a stand-in for BD. */
final class MyAccountTest extends TestCase
{
    private const JOB = '11111111-2222-4333-8444-555555555555';

    /** @var array<string, array{0: mixed, 1?: int}> path => [body, status] */
    private array $answers;

    public function createApplication()
    {
        $app = require __DIR__.'/../../bootstrap/app.php';
        $app->make(Kernel::class)->bootstrap();

        return $app;
    }

    protected function setUp(): void
    {
        parent::setUp();
        config([
            'app.key' => 'base64:'.base64_encode(str_repeat('k', 32)),
            'bd.host' => 'https://bd.test', 'bd.api_key' => 'bd_test', 'bd.site_id' => 'site',
            'bd.site_origin' => 'http://localhost', 'bd.session_cookie' => 'bd_session',
        ]);
        $this->answers = [
            'auth/me' => [['user' => ['email' => 'ada@example.com', 'firstName' => 'Ada <b>'], 'organizationId' => 'org']],
            'customer-portal/subscription' => [['subscription' => [
                'hasAccess' => true, 'type' => 'monthly_subscribed', 'cancelledButActive' => false,
                'expiresAt' => '2026-09-03T10:00:00Z', 'plan' => ['name' => 'Gold'],
            ], 'offerings' => []]],
            'customer-portal/subscription/cancel' => [['cancelAtPeriodEnd' => true]],
            'customer-portal/work' => [['unlinked' => false, 'jobs' => [
                ['id' => self::JOB, 'name' => 'Roof', 'status' => 'in_progress', 'startDate' => null, 'dueDate' => null, 'statusCompletedAt' => null],
                ['id' => '99999999-2222-4333-8444-555555555555', 'name' => 'Boiler', 'status' => 'done', 'startDate' => null, 'dueDate' => null, 'statusCompletedAt' => '2026-08-04T09:00:00Z'],
            ]]],
            'customer-portal/reviews' => [['id' => 'r', 'status' => 'pending']],
            'sites/site/branding' => [[]],
        ];
        Http::fake(function (Request $request) {
            [$body, $status] = [...$this->answers[explode('/api/package/v1/', $request->url())[1]], 200];

            return Http::response($body, $status);
        });
    }

    private function signedIn(): static
    {
        return $this->withCookie('bd_session', 'tok-secret');
    }

    /** @return list<array<string, mixed>> what was posted to `$path` */
    private function posted(string $path): array
    {
        return Http::recorded(fn (Request $r) => $r->method() === 'POST' && str_ends_with($r->url(), $path))
            ->map(fn ($pair) => $pair[0]->data())->values()->all();
    }

    public function test_the_dashboard(): void
    {
        $page = $this->signedIn()->get('/my-account')->assertOk()->assertSeeInOrder([
            'Welcome back, Ada', 'Sign out', 'Your plan', 'Gold', 'Renews Sep 3, 2026.', 'Cancel plan',
            'Current jobs', 'Roof', 'Leave a review', self::JOB, 'Past jobs', 'Boiler', 'Completed Aug 4, 2026', 'Members page', 'Delete my account',
        ]);
        $page->assertDontSee('<b>', false)->assertDontSee('tok-secret');
        $this->assertStringContainsString('no-store', $page->headers->get('Cache-Control'));
    }

    public function test_cancelling_and_keeping_the_plan(): void
    {
        $this->signedIn()->post('/my-account/plan', ['intent' => 'cancel'])->assertRedirect('/my-account?plan=cancelled');
        $this->signedIn()->get('/my-account?plan=cancelled')->assertSee('Keep my plan')->assertDontSee('Cancel plan');
        $this->signedIn()->post('/my-account/plan', ['intent' => 'resume'])->assertRedirect('/my-account?plan=resumed');
        $this->assertSame([['resume' => false], ['resume' => true]], $this->posted('/subscription/cancel'));
    }

    public function test_a_change_that_fails_says_so(): void
    {
        $this->answers['customer-portal/subscription/cancel'] = [['message' => 'no'], 409];
        $this->signedIn()->post('/my-account/plan', ['intent' => 'cancel'])->assertRedirect('/my-account?plan=error');
        $this->signedIn()->post('/my-account/plan', ['intent' => 'other'])->assertRedirect('/my-account?plan=error');
        $this->signedIn()->get('/my-account?plan=error')->assertSee("We couldn't change your plan. Please try again.", false)->assertSee('Cancel plan');
    }

    public function test_an_unreadable_part_leaves_the_rest(): void
    {
        $this->answers['customer-portal/subscription'] = [[], 403];
        $this->answers['customer-portal/work'] = [[], 403];
        $this->signedIn()->get('/my-account')->assertOk()
            ->assertDontSee('Your plan')->assertDontSee("You don't have a plan yet.", false)
            ->assertSee("We couldn't load your jobs just now.", false)->assertDontSee("You don't have any jobs yet.", false);
    }

    public function test_without_a_plan_the_section_needs_one_on_sale(): void
    {
        $this->answers['customer-portal/subscription'] = [['subscription' => null, 'offerings' => [['id' => 'p']]]];
        $this->signedIn()->get('/my-account')
            ->assertSee('Your plan')->assertSee("You don't have a plan yet.", false)->assertSee('href="'.route('subscriptions').'"', false);
        $this->answers['customer-portal/subscription'] = [['subscription' => null, 'offerings' => []]];
        $this->signedIn()->get('/my-account')->assertDontSee('Your plan')->assertDontSee('See plans')->assertSee('Current jobs');
        $this->answers['customer-portal/subscription'] = [[], 403];
        $this->signedIn()->get('/my-account?plan=error')
            ->assertSee("We couldn't change your plan. Please try again.", false)->assertDontSee("You don't have a plan yet.", false);
    }

    public function test_no_jobs_and_no_linked_account(): void
    {
        $this->answers['customer-portal/work'] = [['unlinked' => false, 'jobs' => []]];
        $this->signedIn()->get('/my-account')->assertSee("You don't have any jobs yet.", false);
        $this->answers['customer-portal/work'] = [['unlinked' => true, 'jobs' => []]];
        $this->signedIn()->get('/my-account')->assertSee("We couldn't find any jobs linked to your account yet.", false);
    }

    public function test_a_job_review_names_the_job(): void
    {
        $review = ['rating' => '4', 'title' => 'Tidy', 'body' => 'Good work', 'jobId' => self::JOB];
        $this->signedIn()->followingRedirects()->post('/my-account/review', $review)->assertSee(CustomerAccount::REVIEW_SENT);
        $this->assertSame([['rating' => 4, 'title' => 'Tidy', 'body' => 'Good work', 'jobId' => self::JOB]], $this->posted('/reviews'));
    }

    public function test_a_review_that_fails_keeps_what_was_written(): void
    {
        $this->answers['customer-portal/reviews'] = [['message' => 'no'], 400];
        $this->signedIn()->followingRedirects()
            ->post('/my-account/review', ['rating' => '2', 'body' => 'Kept words', 'jobId' => self::JOB])
            ->assertSee(CustomerAccount::REVIEW_FAILED)->assertSee('Kept words')->assertSee('<details open', false)
            ->assertDontSee(CustomerAccount::REVIEW_SENT);
    }

    public function test_signed_out_nothing_is_changed(): void
    {
        $this->answers['auth/me'] = [[], 401];
        $this->signedIn()->post('/my-account/plan', ['intent' => 'cancel'])->assertRedirect('/my-account');
        $this->signedIn()->post('/my-account/review', ['rating' => '5', 'body' => 'x'])->assertRedirect('/my-account');
        $this->assertSame([], [...$this->posted('/subscription/cancel'), ...$this->posted('/reviews')]);
    }
}

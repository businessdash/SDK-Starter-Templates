<?php

namespace Tests\Feature;

use App\Bd\Bd;
use Illuminate\Contracts\Console\Kernel;
use Illuminate\Foundation\Testing\TestCase;
use Illuminate\Http\Client\Request;
use Illuminate\Support\Facades\Blade;
use Illuminate\Support\Facades\Cache;
use Illuminate\Support\Facades\Http;
use Illuminate\Support\Facades\Route;

/** The plans page, checkout and the paywall, against a stand-in for BD. */
final class PlansTest extends TestCase
{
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
            'cache.default' => 'array', 'session.driver' => 'array',
            'bd.host' => 'https://bd.test', 'bd.api_key' => 'bd_test', 'bd.site_id' => 'site',
            'bd.site_origin' => 'https://shop.test',
        ]);
        // Bd keeps its client between requests; start each test without one.
        (new \ReflectionProperty(Bd::class, 'resolved'))->setValue(null, false);
        $this->answers = [
            'subscriptions' => [['items' => []]],
            'subscriptions/p2/checkout' => [['stripeUrl' => 'https://pay.test/1']],
            'customer-portal/paywall' => [['allowed' => true, 'reason' => 'plan']],
        ];
        Http::preventStrayRequests();
        Http::fake(function (Request $request) {
            [$body, $status] = [...($this->answers[$this->path($request)] ?? [[], 404]), 200];

            return Http::response($body, $status);
        });
    }

    private function path(Request $request): string
    {
        return ltrim(str_replace('/api/package/v1/', '', (string) parse_url($request->url(), PHP_URL_PATH)), '/');
    }

    /** @return list<Request> */
    private function sent(string $path): array
    {
        return Http::recorded(fn (Request $r) => $this->path($r) === $path)->map(fn ($pair) => $pair[0])->values()->all();
    }

    private function as(string $token): static
    {
        return $this->withCredentials()->withCookie('bd_session', $token);
    }

    private function publish(): void
    {
        $cases = json_decode((string) file_get_contents(__DIR__.'/../Fixtures/plans-parity.json'), true)['cases'];
        $this->answers['subscriptions'] = [['items' => $cases[2]['items']]];
    }

    public function test_samples_until_a_plan_is_published(): void
    {
        $this->get('/subscriptions')->assertOk()
            ->assertSee('These are sample plans.')->assertSee('$49.00')->assertSee('14-day free trial')
            ->assertSee('Compare plans')->assertDontSee('/checkout', false);
        $this->get('/subscriptions?billing=year')->assertSee('$490.00')->assertDontSee('$49.00');

        // The first real plan shows on the next visit.
        $this->publish();
        $this->get('/subscriptions')->assertSee('Crew')->assertDontSee('sample');
    }

    public function test_samples_without_keys(): void
    {
        config(['bd.api_key' => null]);
        $this->get('/subscriptions')->assertOk()->assertSee('These are sample plans.');
        Http::assertNothingSent();
    }

    public function test_a_failed_call_shows_an_error_and_no_samples(): void
    {
        foreach ([[[], 500], [['message' => 'no'], 403], [['odd' => true]]] as $answer) {
            $this->answers['subscriptions'] = $answer;
            $this->get('/subscriptions')->assertOk()
                ->assertSee("We couldn't load the plans", false)->assertDontSee('sample plans')->assertDontSee('$49.00');
        }
    }

    public function test_every_way_to_pay(): void
    {
        $this->publish();
        $this->get('/subscriptions')->assertSeeInOrder([
            'Yearly', 'One &lt;van&gt; &amp; a phone.', 'Crew', 'Recommended', '$49.00', '50% off for 3 months',
            'plus $5.00 per rep, at least 3', '14-day free trial', 'Route planner', 'Coming soon',
            'value="p2m"', '$129.00', '/3 months', 'value="p2q"', '$999.00', ' once', 'value="p2l"', 'Compare plans',
            'Route planner', '<td><span class="plan-tag">Coming soon</span></td>',
        ], false)->assertDontSee('<van>', false);
        $this->get('/subscriptions?billing=year')->assertSee('value="p2y"', false)->assertSee('?billing=year" aria-current', false);
    }

    public function test_checkout_goes_out_as_the_customer(): void
    {
        $this->as('tok')->post('/subscriptions/p2/checkout', ['choice' => 'p2y', 'billing' => 'year', 'amountCents' => 1])
            ->assertRedirect('https://pay.test/1');
        [$sent] = $this->sent('subscriptions/p2/checkout');
        $this->assertSame(['tok'], $sent->header('X-BD-Session-Token'));
        $this->assertSame([
            'successUrl' => 'https://shop.test/subscriptions?billing=year&status=success',
            'cancelUrl' => 'https://shop.test/subscriptions?billing=year&status=cancelled',
            'priceId' => 'p2y',
        ], $sent->data());
    }

    public function test_checkout_signed_out_or_refused(): void
    {
        $signIn = '/my-account?next='.urlencode('/subscriptions?billing=year');
        $this->post('/subscriptions/p2/checkout', ['choice' => 'p2y', 'billing' => 'year'])->assertRedirect($signIn);
        $this->assertSame([], $this->sent('subscriptions/p2/checkout'));

        $this->answers['subscriptions/p2/checkout'] = [['message' => 'x'], 401];
        $this->as('old')->post('/subscriptions/p2/checkout', ['billing' => 'year'])->assertRedirect($signIn);

        $this->answers['subscriptions/p2/checkout'] = [['message' => 'You already have this plan.'], 409];
        $this->as('tok')->followingRedirects()->post('/subscriptions/p2/checkout', ['choice' => 'p2m'])->assertSee('You already have this plan.');
    }

    public function test_members_signed_out_goes_to_sign_in_and_back(): void
    {
        $this->get('/members?a=1')->assertRedirect('/my-account?next=%2Fmembers%3Fa%3D1')->assertDontSee('thank you for being one');
        Http::assertNothingSent();

        $this->answers['customer-portal/paywall'] = [[], 401];
        $this->as('old')->get('/members')->assertRedirect('/my-account?next=%2Fmembers');
    }

    public function test_members_without_a_plan(): void
    {
        $this->answers['customer-portal/paywall'] = [['allowed' => false, 'reason' => 'upgrade']];
        $this->as('tok')->get('/members')->assertRedirect('/subscriptions')->assertDontSee('thank you for being one');
        $this->as('tok')->getJson('/members')->assertForbidden()->assertJson(['error' => 'upgrade']);

        // They pay: a no isn't kept, so the next page opens.
        $this->answers['customer-portal/paywall'] = [['allowed' => true, 'reason' => 'plan']];
        $this->as('tok')->get('/members')->assertOk()->assertSee('thank you for being one');
    }

    public function test_it_stays_closed_when_nobody_can_say(): void
    {
        foreach ([[[], 500], [['allowed' => 'yes']], [['allowed' => 1]], [[]], [['available' => false, 'reason' => 'payment_required', 'upgradeUrl' => 'x', 'message' => 'x']]] as $answer) {
            $this->answers['customer-portal/paywall'] = $answer;
            $this->as('tok')->get('/members')->assertStatus(503)
                ->assertSee("We couldn't check your plan")->assertDontSee('thank you for being one');
        }
    }

    public function test_a_yes_is_kept_five_minutes_for_that_customer_and_name(): void
    {
        $page = $this->as('tok')->get('/members')->assertOk();
        $this->assertStringContainsString('no-store', $page->headers->get('Cache-Control'));
        $this->as('tok')->get('/members')->assertOk();
        $this->assertCount(1, $this->sent('customer-portal/paywall'));
        $this->assertSame(['tok'], $this->sent('customer-portal/paywall')[0]->header('X-BD-Session-Token'));

        $this->answers['customer-portal/paywall'] = [['allowed' => false, 'reason' => 'upgrade']];
        $this->as('tok')->get('/members')->assertOk();
        $this->as('someone-else')->get('/members')->assertRedirect('/subscriptions');
        $this->assertFalse(Bd::paywall('pro', 'tok')->allowed);
        $this->assertFalse(Bd::paywall(null, 'tok', organizationId: 'org')->allowed);

        $this->travel(301)->seconds();
        $this->as('tok')->get('/members')->assertRedirect('/subscriptions');
    }

    public function test_the_kept_answer_does_not_name_the_token(): void
    {
        Cache::spy();
        Bd::paywall('pro', 'tok-secret');
        Cache::shouldHaveReceived('put')->once()->withArgs(fn (string $key, string $value, int $seconds) => ! str_contains($key.$value, 'tok-secret') && $seconds === 300);
    }

    public function test_a_broken_cache_only_means_asking_again(): void
    {
        Cache::shouldReceive('get')->andThrow(new \RuntimeException('down'));
        Cache::shouldReceive('put', 'forget')->andThrow(new \RuntimeException('down'));
        $this->assertTrue(Bd::paywall('pro', 'tok')->allowed);
        $this->answers['customer-portal/paywall'] = [[], 500];
        $this->assertSame('unavailable', Bd::paywall('pro', 'tok-2')->reason);
    }

    public function test_part_of_a_page_in_blade(): void
    {
        $blade = "@paywall('pro') Secret @else <x-paywall-notice name=\"pro\" /> @endpaywall @paywall('pro') Again @endpaywall";
        Route::get('/part', fn () => Blade::render($blade))->middleware('web');
        Route::get('/pro', fn () => 'Pro')->middleware(['web', 'paywall:pro']);

        $this->answers['customer-portal/paywall'] = [['allowed' => false, 'reason' => 'upgrade']];
        $this->as('tok')->get('/part')->assertOk()->assertSee('See plans')->assertDontSee('Secret')->assertDontSee('Again');
        // Asked three times on the page, one call.
        $this->assertCount(1, $asked = $this->sent('customer-portal/paywall'));
        $this->assertStringEndsWith('paywall?name=pro', $asked[0]->url());

        $this->answers['customer-portal/paywall'] = [['allowed' => true, 'reason' => 'unlock']];
        $this->as('tok')->get('/part')->assertSee('Secret')->assertDontSee('See plans');
        $this->as('tok')->get('/pro')->assertOk()->assertSee('Pro');
    }

    public function test_sign_in_only_comes_back_to_this_site(): void
    {
        foreach (['//evil.test', '/\\evil.test', "/\t/evil.test", 'https://evil.test'] as $path) {
            $this->assertSame('/my-account', Bd::paywall('pro', '', $path)->href);
        }
        $this->assertSame('/my-account?next=%2Freports', Bd::paywall('pro', '', '/reports')->href);
    }
}

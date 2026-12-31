<?php

namespace Tests\Unit;

use App\Bd\Bd;
use App\Bd\BrandLogo;
use Illuminate\Foundation\Testing\TestCase;
use Illuminate\Http\Client\Request;
use Illuminate\Support\Facades\Blade;
use Illuminate\Support\Facades\Http;

/** Beta sign-up and the business's logo, through this site's own routes. */
class AccessTest extends TestCase
{
    private const PROGRAM = ['key' => 'my-beta', 'kind' => 'beta', 'name' => 'My beta', 'description' => null, 'isOpen' => true, 'roles' => [['key' => 'tester', 'label' => 'Tester']]];

    protected function setUp(): void
    {
        parent::setUp();
        config([
            'app.key' => 'base64:'.base64_encode(str_repeat('k', 32)),
            'cache.default' => 'array',
            'session.driver' => 'array',
            'bd.host' => 'https://bd.test',
            'bd.api_key' => 'bd_test',
            'bd.site_id' => 'site-1',
        ]);
        // Bd keeps its client between requests; start each test without one.
        (new \ReflectionProperty(Bd::class, 'resolved'))->setValue(null, false);
        Http::preventStrayRequests();
    }

    public function test_reads_a_program_signed_out(): void
    {
        Http::fake(['bd.test/*' => Http::response(['program' => self::PROGRAM, 'standing' => null])]);

        $this->getJson('/api/bd-auth/access/my-beta')->assertOk()->assertJsonPath('program.name', 'My beta');

        Http::assertSent(fn (Request $sent) => $sent->url() === 'https://bd.test/api/package/v1/auth/access/my-beta'
            && ! $sent->hasHeader('x-bd-session'));
    }

    public function test_an_expired_session_reads_as_signed_out(): void
    {
        Http::fake(fn (Request $sent) => $sent->hasHeader('x-bd-session')
            ? Http::response(['error' => 'session_token_invalid', 'message' => 'Expired.'], 401)
            : Http::response(['program' => self::PROGRAM, 'standing' => null]));

        $this->withCredentials()->withCookie(config('bd.session_cookie'), 'old')
            ->getJson('/api/bd-auth/access/my-beta')->assertOk()->assertJsonPath('standing', null);
    }

    public function test_applies_with_the_customers_session(): void
    {
        Http::fake(['bd.test/*' => Http::response(['program' => self::PROGRAM, 'standing' => ['status' => 'pending']])]);

        $this->withCredentials()->withCookie(config('bd.session_cookie'), 'tok')
            ->postJson('/api/bd-auth/access/my-beta', ['role' => 'tester', 'note' => 'Hello', 'other' => 'x'])
            ->assertOk()->assertJsonPath('standing.status', 'pending');

        Http::assertSent(fn (Request $sent) => $sent->method() === 'POST'
            && $sent->header('x-bd-session') === ['tok']
            && $sent->data() === ['role' => 'tester', 'note' => 'Hello']);
    }

    public function test_applying_needs_a_session_and_json(): void
    {
        Http::fake();
        $this->postJson('/api/bd-auth/access/my-beta')->assertStatus(401)->assertJsonPath('error', 'session_required');
        $this->post('/api/bd-auth/access/my-beta', ['role' => 'tester'])->assertStatus(415);
        Http::assertNothingSent();
    }

    public function test_passes_on_what_bd_refuses(): void
    {
        Http::fake(['bd.test/*' => Http::response(['error' => 'not_found', 'message' => 'No program "x".'], 404)]);
        $this->getJson('/api/bd-auth/access/x')->assertStatus(404)
            ->assertExactJson(['error' => 'not_found', 'message' => 'No program "x".']);
    }

    public function test_the_logo_is_the_businesss_own_or_whats_inside(): void
    {
        Http::fakeSequence()
            ->push(['orgName' => 'Acme & Sons', 'companyLogoUrl' => 'http://f.test/plain.png', 'logoUrl' => 'https://f.test/a.png'])
            ->push(['orgName' => 'Acme']);

        $drawn = Blade::render('<x-bd-logo height="40">Your Business</x-bd-logo>');
        $this->assertStringContainsString('src="https://f.test/a.png"', $drawn);
        $this->assertStringContainsString('alt="Acme &amp; Sons"', $drawn);
        $this->assertStringNotContainsString('Your Business', $drawn);

        Bd::forget(['bd:marketing']);
        $this->assertSame('Your Business', trim(Blade::render('<x-bd-logo>Your Business</x-bd-logo>')));
    }

    public function test_an_app_logo_is_the_square_one_first(): void
    {
        $branding = ['orgIcon' => 'https://f.test/square.png', 'companyLogoUrl' => 'https://f.test/wide.png'];
        $this->assertSame('https://f.test/square.png', BrandLogo::url($branding, 'app'));
        $this->assertSame('https://f.test/wide.png', BrandLogo::url($branding, 'company'));
        $this->assertNull(BrandLogo::url([], 'app'));
    }
}

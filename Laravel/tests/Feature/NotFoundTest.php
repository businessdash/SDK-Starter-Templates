<?php

namespace Tests\Feature;

use App\Bd\Bd;
use Illuminate\Contracts\Console\Kernel;
use Illuminate\Foundation\Testing\TestCase;
use Illuminate\Http\Client\ConnectionException;
use Illuminate\Support\Facades\Http;

/** An address this site doesn't have, and a BD that doesn't answer. */
final class NotFoundTest extends TestCase
{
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
            'bd.host' => 'https://bd.test', 'bd.api_key' => null, 'bd.site_id' => null,
        ]);
        // Bd keeps its client between requests; start each test without one.
        (new \ReflectionProperty(Bd::class, 'resolved'))->setValue(null, false);
        Http::preventStrayRequests();
    }

    public function test_it_gets_a_page_with_the_sites_header(): void
    {
        foreach (['/no-such-page', '/no/such/page', '/services/roofing/nowhere'] as $path) {
            $this->get($path)
                ->assertNotFound()
                ->assertSee('<h1>Page not found</h1>', false)
                ->assertSee('site-header', false);
        }
    }

    public function test_pages_still_show_when_bd_cant_be_reached(): void
    {
        config(['bd.api_key' => 'bd_test', 'bd.site_id' => 'site']);
        Http::fake(fn () => throw new ConnectionException('Could not resolve host'));

        $this->get('/')->assertOk()->assertSee('site-header', false);
        $this->get('/no-such-page')->assertNotFound()->assertSee('<h1>Page not found</h1>', false);
        // Pages that ask BD directly, not through Bd::remember or Bd::attempt.
        foreach (['/store/p-board', '/store/compare?ids=p-board,p2', '/subscriptions', '/cart', '/blog/post-0'] as $path) {
            $status = $this->get($path)->assertSee('site-header', false)->status();
            $this->assertLessThan(500, $status, $path);
        }
    }
}

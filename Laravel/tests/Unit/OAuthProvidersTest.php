<?php

namespace Tests\Unit;

use App\Bd\SignInCore;
use PHPUnit\Framework\TestCase;

/** BD_OAUTH_PROVIDERS: which "Continue with …" buttons the site shows. */
class OAuthProvidersTest extends TestCase
{
    public function test_reads_a_setting_in_the_screens_order(): void
    {
        $this->assertSame(['apple', 'google', 'discord'], SignInCore::parseProviders('google, apple,DISCORD'));
        $this->assertSame(['github'], SignInCore::parseProviders('github myspace'));
        $this->assertSame(
            [],
            SignInCore::parseProviders('vercel, Microsoft linkedin,slack xero'),
        );
    }

    public function test_every_provider_has_a_label(): void
    {
        $this->assertCount(4, SignInCore::PROVIDERS);
        foreach (SignInCore::PROVIDERS as $id) {
            $this->assertArrayHasKey($id, SignInCore::CONTINUE_WITH);
        }
    }

    public function test_unset_or_empty_is_none(): void
    {
        foreach ([null, '', 'none', ' , '] as $off) {
            $this->assertSame([], SignInCore::parseProviders($off));
        }
    }
}

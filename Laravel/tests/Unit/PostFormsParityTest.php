<?php

namespace Tests\Unit;

use App\Support\PostForms;
use PHPUnit\Framework\TestCase;

/**
 * Replays `post-forms-parity.json`: a post's safe HTML, and where the SDK's
 * `splitPostForms` cuts it. The Phoenix and Vapor starters replay the same file.
 */
class PostFormsParityTest extends TestCase
{
    public function test_it_cuts_a_post_where_the_sdk_does(): void
    {
        $path = dirname(__DIR__).'/Fixtures/post-forms-parity.json';
        $cases = json_decode(file_get_contents($path), true, flags: JSON_THROW_ON_ERROR)['cases'];
        $this->assertNotEmpty($cases);
        foreach ($cases as $case) {
            $this->assertSame($case['parts'], PostForms::split($case['input']), $case['input']);
        }
    }
}

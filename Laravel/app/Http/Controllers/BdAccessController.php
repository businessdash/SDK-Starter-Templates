<?php

namespace App\Http\Controllers;

use App\Bd\Access;
use App\Bd\Bd;
use App\Bd\BrandLogo;
use App\Bd\Client;
use App\Bd\CustomerAnswer;
use Illuminate\Http\JsonResponse;
use Illuminate\Http\Request;

/**
 * Two more of the JS SDK's `createAuthHandler` routes, in PHP, so its
 * `createBetaSignup` and `<bd-logo>` work on this site's pages:
 *
 *   GET  /api/bd-auth/access/{program}   a beta or waitlist, and where the customer stands
 *   POST /api/bd-auth/access/{program}   { role?, note? } → applies for the signed-in customer
 *   GET  /api/bd-auth/branding           the business's logos
 *
 * POSTs must be JSON (a cross-site form can't send that without a CORS
 * preflight), which is why the path is outside Laravel's CSRF check.
 */
class BdAccessController extends Controller
{
    public function access(Request $request, string $program): JsonResponse
    {
        $session = $request->cookie(config('bd.session_cookie'));
        $session = is_string($session) && $session !== '' ? $session : null;

        if ($request->isMethod('POST')) {
            if (! str_contains(strtolower((string) $request->header('Content-Type')), 'application/json')) {
                return $this->answer(CustomerAnswer::refused(415, 'unsupported_media_type', 'Send JSON.'));
            }
            $input = json_decode($request->getContent(), true);
            if (! is_array($input) || (array_is_list($input) && $input !== [])) {
                return $this->answer(CustomerAnswer::refused(400, 'invalid_json', 'Check the form and try again.'));
            }

            return $this->answer(Access::apply(Bd::client(), $program, $session, $input));
        }

        return $this->answer(Access::program(Bd::client(), $program, $session));
    }

    public function branding(): JsonResponse
    {
        $branding = Bd::attempt(fn (Client $bd) => $bd->marketing()->branding()) ?? BrandLogo::branding();
        if (! $branding) {
            return $this->answer(CustomerAnswer::refused(503, 'unavailable', Access::UNAVAILABLE));
        }

        return response()->json($branding)->header('Cache-Control', 'private, max-age=60');
    }

    private function answer(CustomerAnswer $answer): JsonResponse
    {
        return response()
            ->json(
                $answer->isAnswered() ? $answer->body : ['error' => $answer->code, 'message' => $answer->message],
                $answer->status,
            )
            ->header('Cache-Control', 'no-store');
    }
}

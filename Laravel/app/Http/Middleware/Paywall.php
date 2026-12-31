<?php

namespace App\Http\Middleware;

use App\Bd\Bd;
use Closure;
use Illuminate\Http\Request;
use Symfony\Component\HttpFoundation\Response;

/**
 * `->middleware('paywall:pro')`, or `'paywall'` for any plan. The route doesn't
 * run at all for someone who can't see it: signed out they go to sign in and
 * come back, without the plan they go to the plans page.
 */
final class Paywall
{
    public function handle(Request $request, Closure $next, ?string $name = null): Response
    {
        $access = Bd::paywall($name);
        if ($access->allowed) {
            $response = $next($request);
        } elseif ($request->expectsJson()) {
            $response = response()->json(
                ['error' => $access->reason, 'href' => $access->href],
                ['sign_in' => 401, 'upgrade' => 403][$access->reason] ?? 503,
            );
        } elseif ($access->reason === 'unavailable') {
            // Not to the plans page: they may already have paid.
            $response = response()->view('pages.paywall-unavailable', ['access' => $access], 503);
        } else {
            $response = redirect($access->href);
        }
        $response->headers->set('Cache-Control', 'no-store, private');

        return $response;
    }
}

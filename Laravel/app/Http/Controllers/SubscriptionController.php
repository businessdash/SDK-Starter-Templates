<?php

namespace App\Http\Controllers;

use App\Bd\Bd;
use App\Bd\BdApiException;
use App\Bd\Plans;
use App\Support\CartVisitor;
use Illuminate\Http\RedirectResponse;
use Illuminate\Http\Request;
use Illuminate\View\View;

class SubscriptionController extends Controller
{
    private const FAILED = 'We couldn\'t start your checkout. Please try again in a minute.';

    public function index(Request $request): View
    {
        $plans = Plans::published();

        return view('pages.subscriptions', [
            'page' => $plans === null ? null : Plans::page($plans, $request->query('billing')),
            'cartCount' => CartVisitor::itemCount($request),
        ]);
    }

    public function checkout(Request $request, string $id): RedirectResponse
    {
        $here = '/subscriptions'.($request->input('billing') === 'year' ? '?billing=year' : '');
        $signIn = redirect()->route('portal', ['next' => $here]);

        // A plan belongs to a person: checkout runs as the signed-in customer.
        $token = $request->cookie(config('bd.session_cookie'));
        if (! is_string($token) || $token === '') {
            return $signIn;
        }
        $client = Bd::client();
        if (! $client) {
            return redirect($here)->with('subscription_error', self::FAILED);
        }

        // `choice` is a price id, or "price id|bonus price id". Business Dash
        // checks both, and takes the amount from the plan, never from here.
        [$priceId, $bonusPriceId] = array_pad(explode('|', $request->string('choice')->toString(), 2), 2, '');
        $back = $client->siteOrigin().$here.(str_contains($here, '?') ? '&' : '?').'status=';
        $input = array_filter([
            'successUrl' => $back.'success',
            'cancelUrl' => $back.'cancelled',
            'priceId' => $priceId ?: null,
            'bonusPriceId' => $bonusPriceId ?: null,
            'couponCode' => $request->string('couponCode')->trim()->toString() ?: null,
        ]);
        try {
            $url = $client->subscriptions()->checkout($id, $input, $token)['stripeUrl'] ?? null;
        } catch (\Throwable $e) {
            if ($e instanceof BdApiException && $e->status === 401) {
                return $signIn;
            }
            // A coupon that doesn't fit, a plan already held: Business Dash
            // says why in words the customer can act on.
            $message = $e instanceof BdApiException && $e->status < 500 ? data_get($e->body, 'message') : null;
            if (! is_string($message)) {
                report($e);
                $message = self::FAILED;
            }

            return redirect($here)->with('subscription_error', $message);
        }

        return is_string($url)
            ? redirect()->away($url, 303)
            : redirect($here)->with('subscription_error', self::FAILED);
    }
}

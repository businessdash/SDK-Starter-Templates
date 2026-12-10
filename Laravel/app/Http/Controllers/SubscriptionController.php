<?php

namespace App\Http\Controllers;

use App\Bd\Bd;
use App\Bd\BdApiException;
use App\Bd\Client;
use App\Support\CartVisitor;
use Illuminate\Http\RedirectResponse;
use Illuminate\Http\Request;
use Illuminate\View\View;

class SubscriptionController extends Controller
{
    public function index(Request $request): View
    {
        $plans = Bd::remember(
            'subscriptions:plans',
            ['bd:subscriptions'],
            static fn (Client $c) => $c->subscriptions()->plans(),
            default: ['items' => []],
        );

        return view('pages.subscriptions', [
            'plans' => $plans['items'] ?? [],
            'cartCount' => CartVisitor::itemCount($request),
        ]);
    }

    public function checkout(Request $request, string $id): RedirectResponse
    {
        // A plan belongs to a person: checkout runs as the signed-in customer.
        $token = $request->cookie(config('bd.session_cookie'));
        if (! is_string($token) || $token === '') {
            return redirect()->route('portal')
                ->with('subscription_error', 'Sign in to subscribe.');
        }

        // `choice` is a price id, or "price id|bonus price id".
        [$priceId, $bonusPriceId] = array_pad(explode('|', $request->string('choice')->toString(), 2), 2, '');
        $input = array_filter([
            'successUrl' => route('subscriptions').'?status=success',
            'cancelUrl' => route('subscriptions').'?status=cancelled',
            'priceId' => $priceId ?: null,
            'bonusPriceId' => $bonusPriceId ?: null,
            'couponCode' => $request->string('couponCode')->trim()->toString() ?: null,
        ]);
        $client = Bd::client();
        if (! $client) {
            return back()->with('subscription_error', 'Could not start checkout.');
        }
        try {
            $session = $client->subscriptions()->checkout($id, $input, $token);
        } catch (BdApiException $e) {
            // A coupon that doesn't fit, a plan already held: BusinessDash
            // says why in words the customer can act on.
            $message = data_get($e->body, 'message');
            if ($e->status >= 500 || ! is_string($message)) {
                report($e);
                $message = 'Could not start checkout.';
            }

            return back()->withInput()->with('subscription_error', $message);
        }

        $url = $session['stripeUrl'] ?? $session['url'] ?? null;
        if (! is_string($url)) {
            return back()->with('subscription_error', 'Could not start checkout.');
        }

        return redirect()->away($url, 303);
    }
}

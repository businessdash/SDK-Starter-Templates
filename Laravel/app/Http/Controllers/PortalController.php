<?php

namespace App\Http\Controllers;

use App\Bd\Auth;
use App\Bd\Bd;
use App\Bd\Resources\Portal;
use App\Bd\SignInCore;
use App\Support\CustomerAccount;
use Illuminate\Http\RedirectResponse;
use Illuminate\Http\Request;
use Illuminate\Http\Response;

/**
 * Customer portal. Everything here is per-customer, so nothing is cached —
 * no `Bd::remember()` here, and the pages are sent `no-store`. What the plan
 * and the jobs say is worked out in App\Support\CustomerAccount.
 */
class PortalController extends Controller
{
    public function index(Request $request): Response|RedirectResponse
    {
        // Back to the page that sent the visitor here (an invitation that
        // needs the invited account), once they're signed in.
        $next = SignInCore::safeNext($request->query('next'));
        $session = $this->session($request);
        if ($session && $next !== null) {
            return redirect($next);
        }
        if (! $session) {
            // The business's own sign-in screen, right here (App\Livewire\SignIn).
            $failed = $request->query('bd_oauth_error');
            $message = $request->query('bd_oauth_message');

            return $this->page('pages.sign-in', [
                'start' => $request->query('start') === 'create' ? 'createAccount' : 'signIn',
                // Back from a provider that didn't finish.
                'problem' => is_string($failed) && $failed !== ''
                    ? (is_string($message) && $message !== '' ? $message : 'Sign-in didn\'t finish. Try again.')
                    : null,
                'next' => $next,
            ]);
        }

        $result = $request->query('plan');
        $result = is_string($result) ? $result : null;

        return $this->page('pages.my-account', [
            'user' => $session['user'] ?? null,
            'planSection' => CustomerAccount::planSection(
                $this->ask($request, $session, static fn (Portal $portal) => $portal->subscription()),
                $result,
            ),
            'work' => CustomerAccount::work(
                $this->ask($request, $session, static fn (Portal $portal) => $portal->getWork()),
            ),
        ]);
    }

    /**
     * Cancel the plan at the end of the paid period, or take the cancel back.
     * `?plan=` says what happened, because the stored status lags until the
     * payment provider confirms.
     */
    public function changePlan(Request $request): RedirectResponse
    {
        $session = $this->session($request);
        if (! $session) {
            return redirect()->route('portal');
        }
        $intent = $request->input('intent');
        $changed = match ($intent) {
            'cancel' => $this->ask($request, $session, static fn (Portal $portal) => $portal->cancelSubscription()),
            'resume' => $this->ask($request, $session, static fn (Portal $portal) => $portal->resumeSubscription()),
            default => null,
        };

        return redirect()->route('portal', [
            'plan' => $changed === null ? 'error' : ($intent === 'cancel' ? 'cancelled' : 'resumed'),
        ]);
    }

    /** A review of the business, or of one of the customer's jobs (`jobId`). */
    public function submitReview(Request $request): RedirectResponse
    {
        $session = $this->session($request);
        if (! $session) {
            return redirect()->route('portal');
        }

        $checked = CustomerAccount::review($request->only(['rating', 'title', 'body', 'jobId']));
        $error = $checked['ok'] ? null : $checked['error'];
        if ($checked['ok']) {
            $review = $checked['review'];
            $sent = $this->ask($request, $session, static fn (Portal $portal) => $portal->submitReview($review));
            $error = $sent === null ? CustomerAccount::REVIEW_FAILED : null;
        }

        // Refused: back to the form they were on, with what they wrote.
        return $error === null
            ? redirect()->route('portal')->with('review_status', CustomerAccount::REVIEW_SENT)
            : redirect()->route('portal')->withInput()->with('review_error', $error);
    }

    /**
     * One portal call as this customer. Null when it fails for any reason,
     * so one part of the page can fail and the rest still shows.
     *
     * @param  array<string, mixed>  $session
     * @param  callable(Portal): array<mixed>  $call
     * @return array<mixed>|null
     */
    private function ask(Request $request, array $session, callable $call): ?array
    {
        try {
            $token = (string) $request->cookie(config('bd.session_cookie'));

            return $call(Bd::client()->portal($token, $session['organizationId'] ?? null));
        } catch (\Throwable $e) {
            report($e);

            return null;
        }
    }

    /** @param array<string, mixed> $data */
    private function page(string $view, array $data): Response
    {
        return response()->view($view, $data)->header('Cache-Control', 'no-store, private');
    }

    /** @return array<string, mixed>|null */
    private function session(Request $request): ?array
    {
        $auth = Auth::fromConfig();
        if (! $auth) {
            return null;
        }

        $cookie = $request->cookie(config('bd.session_cookie'));

        return $auth->session(is_string($cookie) ? $cookie : null);
    }
}

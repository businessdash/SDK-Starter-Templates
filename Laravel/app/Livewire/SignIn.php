<?php

namespace App\Livewire;

use App\Bd\Bd;
use App\Bd\CustomerAnswer;
use App\Bd\CustomerAuth;
use App\Bd\SignInCore as Core;
use Illuminate\Contracts\View\View;
use Illuminate\Support\Facades\Cache;
use Illuminate\Support\Facades\Cookie;
use Illuminate\Support\Facades\Crypt;
use Livewire\Attributes\Locked;
use Livewire\Component;

/**
 * The business's sign-in screen on /my-account, as a Livewire component.
 *
 * The same screen every BD starter shows (`<BdSignIn>`, the Swift app's
 * `BdSignInView`, Kotlin's `:bd-sign-in`): the business's logo, name and brand
 * colours, email and password, a new account confirmed by a 6-digit emailed
 * code, a forgotten password reset by code, and "Continue with Google / Apple
 * / GitHub / Discord". Words, checks and colours are `App\Bd\SignInCore` (a
 * port of `@businessdash/sdk/sign-in-core`); the markup and
 * `public/bd-sign-in.css` are the SDK screen's.
 *
 * Nothing here signs anyone in by itself: every step is
 * `CustomerAuth::forward` — BD's `auth/customer/*`, which runs it through
 * WorkOS. "Continue with …" is a plain link to
 * `/api/bd-auth/customer/oauth/{provider}`.
 *
 *  - Leaving a box you typed in checks it; a box marked wrong is checked
 *    again as you type, until it's right.
 *  - The button checks every box first and sends nothing until they're
 *    right. BD's answers about a box (a weak password, a wrong code) land
 *    under it; the rest above the button.
 *  - Six digits in the code box send it.
 *
 * A finished sign-in sets the httpOnly `bd_session` cookie on Livewire's own
 * response (queued, like any cookie in a `web` request) and reloads
 * /my-account. The code step's details — the pending id, and the password a
 * resend needs — travel sealed with APP_KEY, never readable by the page.
 */
class SignIn extends Component
{
    private const EMPTY = ['firstName' => '', 'lastName' => '', 'email' => '', 'password' => '', 'code' => '', 'newPassword' => ''];

    #[Locked]
    public string $step = 'signIn';

    /** What's typed in each box. */
    public array $values = self::EMPTY;

    /** Box → what's wrong with it. */
    #[Locked]
    public array $wrong = [];

    /** Above the button: what went wrong that isn't about one box. */
    #[Locked]
    public ?string $problem = null;

    #[Locked]
    public ?string $notice = null;

    /** The code step: why a code was sent (signUp, reset, verify) and where to. */
    #[Locked]
    public ?string $purpose = null;

    #[Locked]
    public ?string $codeEmail = null;

    /** The rest of the code step, sealed. */
    #[Locked]
    public ?string $sealed = null;

    /** Where to go once signed in (`/my-account?next=…`): a path on this site. */
    #[Locked]
    public ?string $next = null;

    public function mount(string $start = 'signIn', ?string $problem = null, ?string $next = null): void
    {
        $this->step = $start === 'createAccount' ? 'createAccount' : 'signIn';
        // Back from a provider that didn't finish.
        $this->problem = $problem;
        $this->next = Core::safeNext($next);
    }

    /**
     * A box the page sent: when it's left after typing, or as it's typed in
     * while marked wrong (so the message goes the moment it's right, and
     * never appears early), and with the button.
     */
    public function updatedValues(mixed $value, string $field): void
    {
        if (! array_key_exists($field, self::EMPTY)) {
            unset($this->values[$field]);

            return;
        }
        $value = is_string($value) ? $value : '';
        $this->values[$field] = $field === 'code' ? substr(preg_replace('/[^0-9]/', '', $value), 0, 6) : $value;

        if (in_array($field, $this->fields(), true)) {
            $this->mark($field, $this->check($field));
        }
    }

    public function submit(): void
    {
        $this->problem = null;
        $this->notice = null;

        $wrong = [];
        foreach ($this->fields() as $field) {
            if ($message = $this->check($field)) {
                $wrong[$field] = $message;
            }
        }
        $this->wrong = $wrong;
        if ($wrong) {
            $this->focus(array_key_first($wrong));

            return;
        }

        match ($this->step) {
            'createAccount' => $this->createAccount(),
            'forgot' => $this->forgot(),
            'code' => $this->verify(),
            default => $this->signIn(),
        };
    }

    public function go(string $to): void
    {
        if (in_array($to, ['signIn', 'createAccount', 'forgot'], true)) {
            $this->moveTo($to, $to === 'createAccount' ? 'firstName' : 'email');
        }
    }

    public function resend(): void
    {
        $pending = $this->unseal();
        if ($this->step !== 'code' || ! $pending) {
            return;
        }
        $this->problem = null;

        $answer = match ($this->purpose) {
            'signUp' => $this->forward('sign-up', array_intersect_key($pending, array_flip(['email', 'password', 'firstName', 'lastName']))),
            'verify' => $this->forward('sign-in', ['email' => $pending['email'], 'password' => $pending['password']]),
            default => $this->forward('forgot-password', ['email' => $pending['email']]),
        };
        unset($pending['pendingId']);

        $answer->isAnswered()
            ? $this->toCode($answer, $this->purpose, $pending, Core::WORDS['codeResent'])
            : $this->finish($answer);
    }

    // ── Steps ────────────────────────────────────────────────────────────────

    private function signIn(): void
    {
        $details = ['email' => $this->email(), 'password' => $this->values['password']];
        $answer = $this->forward('sign-in', $details);

        // An answer without a session: WorkOS wants the email confirmed first, and has sent a code.
        $answer->isAnswered() ? $this->toCode($answer, 'verify', $details) : $this->finish($answer);
    }

    private function createAccount(): void
    {
        $details = array_filter([
            'email' => $this->email(),
            'password' => $this->values['password'],
            'firstName' => trim($this->values['firstName']),
            'lastName' => trim($this->values['lastName']),
        ], fn ($value) => $value !== '');
        $answer = $this->forward('sign-up', $details);

        $answer->isAnswered() ? $this->toCode($answer, 'signUp', $details) : $this->finish($answer);
    }

    private function forgot(): void
    {
        $details = ['email' => $this->email()];
        $answer = $this->forward('forgot-password', $details);

        $answer->isAnswered() ? $this->toCode($answer, 'reset', $details) : $this->finish($answer);
    }

    private function verify(): void
    {
        $pending = $this->unseal();
        if (! $pending) {
            $this->moveTo('signIn', 'email');
            $this->problem = 'That code has expired. Start again.';

            return;
        }
        $body = ['pendingId' => $pending['pendingId'], 'code' => $this->values['code']];
        if ($this->purpose === 'reset') {
            $body['newPassword'] = $this->values['newPassword'];
        }
        $answer = $this->forward('verify', $body);

        $this->finish($answer->isAnswered() ? CustomerAnswer::refused(502, 'unavailable', CustomerAuth::UNAVAILABLE) : $answer);
    }

    private function toCode(CustomerAnswer $answer, string $purpose, array $details, ?string $notice = null): void
    {
        $id = $answer->pendingId();
        if (! $id) {
            $this->finish(CustomerAnswer::refused(502, 'unavailable', CustomerAuth::UNAVAILABLE));

            return;
        }
        $this->moveTo('code', 'code');
        $this->purpose = $purpose;
        $this->codeEmail = $details['email'];
        $this->sealed = Crypt::encryptString(json_encode($details + ['pendingId' => $id]));
        $this->notice = $notice;
    }

    private function finish(CustomerAnswer $answer): void
    {
        if ($answer->isSignedIn()) {
            Cookie::queue(CustomerAuth::sessionCookie(request(), $answer->token, $answer->expiresAt));
            $this->values = self::EMPTY;
            $this->sealed = null;
            $this->redirect($this->next ?? route('portal'));

            return;
        }

        $field = $answer->code ? Core::fieldFor($answer->code, $this->fields()) : null;
        if ($field) {
            $this->wrong[$field] = $answer->message;
            $this->focus($field);
        } else {
            $this->problem = $answer->message ?? CustomerAuth::UNAVAILABLE;
        }
    }

    private function moveTo(string $step, string $focus): void
    {
        $this->step = $step;
        if ($step !== 'code') {
            $this->purpose = null;
            $this->codeEmail = null;
            $this->sealed = null;
        }
        $this->wrong = [];
        $this->problem = null;
        $this->notice = null;
        $this->values = array_merge($this->values, ['password' => '', 'code' => '', 'newPassword' => '']);
        $this->focus($focus);
    }

    private function forward(string $path, array $body): CustomerAnswer
    {
        return CustomerAuth::forward(Bd::client(), $path, $body);
    }

    /** @return array<string, string>|null */
    private function unseal(): ?array
    {
        try {
            $pending = json_decode(Crypt::decryptString((string) $this->sealed), true);
        } catch (\Throwable) {
            return null;
        }

        return is_array($pending) && is_string($pending['pendingId'] ?? null) && is_string($pending['email'] ?? null)
            ? $pending
            : null;
    }

    // ── Boxes and checks ─────────────────────────────────────────────────────

    /** @return array<int, string> */
    private function fields(): array
    {
        return match ($this->step) {
            'createAccount' => ['firstName', 'lastName', 'email', 'password'],
            'forgot' => ['email'],
            'code' => $this->purpose === 'reset' ? ['code', 'newPassword'] : ['code'],
            default => ['email', 'password'],
        };
    }

    private function check(string $field): ?string
    {
        return Core::problem($field, (string) ($this->values[$field] ?? ''), $this->step);
    }

    private function mark(string $field, ?string $message): void
    {
        if ($message === null) {
            unset($this->wrong[$field]);
        } else {
            $this->wrong[$field] = $message;
        }
    }

    private function email(): string
    {
        return trim((string) $this->values['email']);
    }

    private function focus(string $field): void
    {
        $this->dispatch('bd-sign-in-focus', id: 'bd-sign-in-'.$field);
    }

    // ── The screen ───────────────────────────────────────────────────────────

    public function render(): View
    {
        $options = $this->options();

        return view('livewire.sign-in', [
            'options' => $options,
            'texts' => $this->texts($options),
            'rows' => $this->rows(),
            'marks' => self::MARKS,
        ]);
    }

    /** The boxes, first and last name sharing a row, with what each input needs. */
    private function rows(): array
    {
        $autoSend = $this->step === 'code' && $this->purpose !== 'reset';
        $boxes = array_map(fn (string $field) => [
            'field' => $field,
            'label' => Core::LABELS[$field],
            'type' => match ($field) {
                'email' => 'email',
                'password', 'newPassword' => 'password',
                default => 'text',
            },
            'autocomplete' => match ($field) {
                'firstName' => 'given-name',
                'lastName' => 'family-name',
                'email' => 'email',
                'password' => $this->step === 'createAccount' ? 'new-password' : 'current-password',
                'code' => 'one-time-code',
                'newPassword' => 'new-password',
            },
            'inputmode' => match ($field) {
                'email' => 'email',
                'code' => 'numeric',
                default => null,
            },
            // Six digits send the code (a reset waits for the new password).
            'autoSend' => $field === 'code' && $autoSend,
        ], $this->fields());

        return $boxes[0]['field'] === 'firstName'
            ? [[$boxes[0], $boxes[1]], ...array_map(fn ($box) => [$box], array_slice($boxes, 2))]
            : array_map(fn ($box) => [$box], $boxes);
    }

    private function texts(array $options): array
    {
        $w = Core::WORDS;
        $name = $options['name'];

        return match ($this->step) {
            'createAccount' => [
                'title' => $name ? Core::fill($w['createTitle'], ['name' => $name]) : $w['createTitleNoName'],
                'subtitle' => $name ? Core::fill($w['createSubtitle'], ['name' => $name]) : $w['createSubtitleNoName'],
                'primary' => $w['createAccount'],
                'hint' => $w['passwordRule'],
                'links' => [['signIn', $w['haveAccount']]],
            ],
            'forgot' => [
                'title' => $w['forgotTitle'],
                'subtitle' => $w['forgotSubtitle'],
                'primary' => $w['sendCode'],
                'hint' => null,
                'links' => [['signIn', $w['backToSignIn']]],
            ],
            'code' => [
                'title' => $w['codeTitle'],
                'subtitle' => Core::fill(
                    $this->purpose === 'reset' ? $w['codeResetSubtitle'] : $w['codeSubtitle'],
                    ['email' => (string) $this->codeEmail],
                ),
                'primary' => $w['confirm'],
                'hint' => $this->purpose === 'reset' ? $w['passwordRule'] : null,
                'links' => [['resend', $w['resendCode']], ['signIn', $w['backToSignIn']]],
            ],
            default => [
                'title' => $name ? Core::fill($w['signInTitle'], ['name' => $name]) : $w['signInTitleNoName'],
                'subtitle' => 'Sign in to see your jobs and invoices.',
                'primary' => $w['signIn'],
                'hint' => null,
                'links' => $options['password']
                    ? [['forgot', $w['forgotPassword']], ['createAccount', $w['noAccount']]]
                    : [],
            ],
        };
    }

    /** BD's options for the screen (name, logo, colours, providers), for a minute. */
    private function options(): array
    {
        try {
            $hit = Cache::get('bd:sign-in-options');
        } catch (\Throwable) {
            $hit = null;
        }
        if (is_array($hit)) {
            return $hit;
        }

        $answer = CustomerAuth::forward(Bd::client(), 'options');
        if (! $answer->isAnswered()) {
            return ['name' => null, 'password' => true, 'oauth' => [], 'style' => '', 'logoUrl' => null];
        }
        $body = $answer->body;
        $name = is_string($body['name'] ?? null) ? trim($body['name']) : '';
        $logo = $body['logoUrl'] ?? null;
        $options = [
            'name' => $name !== '' ? $name : null,
            'password' => ($body['password'] ?? true) !== false,
            // What BD offers, of what BD_OAUTH_PROVIDERS chose.
            'oauth' => array_values(array_filter(Core::chosenProviders(), fn ($id) => in_array($id, (array) ($body['oauth'] ?? []), true))),
            'style' => Core::paletteStyle($body['primaryColor'] ?? null, $body['secondaryColor'] ?? null),
            'logoUrl' => is_string($logo) && str_starts_with($logo, 'https://') ? $logo : null,
        ];
        try {
            Cache::put('bd:sign-in-options', $options, 60);
        } catch (\Throwable) {
            // No cache store: ask BD each time.
        }

        return $options;
    }

    /**
     * The Apple logo: the ONE place this starter draws it.
     * PLACEHOLDER: this is not Apple's artwork. Apple only allows its own logo
     * files (Apple Design Resources, "logo for a button with text"), and their
     * licence has to be accepted by the account owner first. When
     * sdk/brand-buttons/apple/apple-logo-{white,black}.svg exist in the
     * BusinessDash repo, replace this with them (white on the black button,
     * black on the white one in dark mode). Never draw a new Apple logo here.
     */
    private const APPLE_LOGO = '<svg viewBox="0 0 24 24" aria-hidden="true" fill="currentColor"><path d="M16.37 12.6c-.02-2.2 1.8-3.26 1.88-3.31-1.03-1.5-2.62-1.7-3.18-1.73-1.35-.14-2.64.8-3.33.8-.69 0-1.74-.78-2.87-.76-1.47.02-2.83.86-3.59 2.18-1.53 2.66-.39 6.6 1.1 8.75.73 1.05 1.6 2.24 2.73 2.2 1.1-.05 1.51-.71 2.84-.71 1.32 0 1.7.71 2.86.69 1.18-.02 1.93-1.07 2.65-2.13.84-1.22 1.18-2.4 1.2-2.46-.03-.01-2.3-.88-2.32-3.5zM14.2 6.13c.6-.73 1.01-1.75.9-2.76-.87.04-1.92.58-2.54 1.3-.56.64-1.05 1.67-.92 2.66.97.08 1.96-.49 2.56-1.2z"/></svg>';

    /**
     * The providers' marks. Google's G is Google's own image (public/brand-buttons,
     * light and dark) and Discord's symbol is Discord's own file, unaltered:
     * sdk/brand-buttons/README.md.
     */
    private const MARKS = [
        'apple' => self::APPLE_LOGO,
        'github' => '<svg viewBox="0 0 24 24" aria-hidden="true" fill="currentColor"><path d="M12 .5a11.5 11.5 0 0 0-3.64 22.41c.58.1.79-.25.79-.56v-2c-3.2.7-3.88-1.37-3.88-1.37-.52-1.33-1.28-1.69-1.28-1.69-1.05-.71.08-.7.08-.7 1.16.08 1.77 1.19 1.77 1.19 1.03 1.77 2.7 1.26 3.36.96.1-.75.4-1.26.73-1.55-2.55-.29-5.24-1.28-5.24-5.68 0-1.26.45-2.28 1.19-3.09-.12-.29-.52-1.46.11-3.04 0 0 .97-.31 3.17 1.18a10.9 10.9 0 0 1 5.77 0c2.2-1.49 3.17-1.18 3.17-1.18.63 1.58.23 2.75.11 3.04.74.81 1.19 1.83 1.19 3.09 0 4.41-2.69 5.38-5.26 5.67.41.36.78 1.06.78 2.14v3.17c0 .31.21.67.8.56A11.5 11.5 0 0 0 12 .5z"/></svg>',
        'discord' => '<svg viewBox="0 0 126.644 96" width="23.75" height="18" aria-hidden="true" fill="#fff"><path d="M81.15,0c-1.2376,2.1973-2.3489,4.4704-3.3591,6.794-9.5975-1.4396-19.3718-1.4396-28.9945,0-.985-2.3236-2.1216-4.5967-3.3591-6.794-9.0166,1.5407-17.8059,4.2431-26.1405,8.0568C2.779,32.5304-1.6914,56.3725.5312,79.8863c9.6732,7.1476,20.5083,12.603,32.0505,16.0884,2.6014-3.4854,4.8998-7.1981,6.8698-11.0623-3.738-1.3891-7.3497-3.1318-10.8098-5.1523.9092-.6567,1.7932-1.3386,2.6519-1.9953,20.281,9.547,43.7696,9.547,64.0758,0,.8587.7072,1.7427,1.3891,2.6519,1.9953-3.4601,2.0457-7.0718,3.7632-10.835,5.1776,1.97,3.8642,4.2683,7.5769,6.8698,11.0623,11.5419-3.4854,22.3769-8.9156,32.0509-16.0631,2.626-27.2771-4.496-50.9172-18.817-71.8548C98.9811,4.2684,90.1918,1.5659,81.1752.0505l-.0252-.0505ZM42.2802,65.4144c-6.2383,0-11.4159-5.6575-11.4159-12.6535s4.9755-12.6788,11.3907-12.6788,11.5169,5.708,11.4159,12.6788c-.101,6.9708-5.026,12.6535-11.3907,12.6535ZM84.3576,65.4144c-6.2637,0-11.3907-5.6575-11.3907-12.6535s4.9755-12.6788,11.3907-12.6788,11.4917,5.708,11.3906,12.6788c-.101,6.9708-5.026,12.6535-11.3906,12.6535Z"/></svg>',
        'google' => '<picture><source media="(prefers-color-scheme: dark)" srcset="/brand-buttons/g_dark@1x.png 1x, /brand-buttons/g_dark@2x.png 2x"><img src="/brand-buttons/g_light@1x.png" srcset="/brand-buttons/g_light@1x.png 1x, /brand-buttons/g_light@2x.png 2x" width="20" height="20" alt=""></picture>',
    ];
}

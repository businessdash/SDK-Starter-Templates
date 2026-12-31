<?php

namespace App\Support;

/**
 * What /my-account says about a customer's plan and jobs, worked out from
 * BD's answers (`portal.subscription`, `portal.getWork`). Plain functions, so
 * they're tested without a request (tests/Unit/CustomerAccountTest.php).
 */
final class CustomerAccount
{
    public const REVIEW_SENT = 'Thanks! Your review was submitted and will appear once it\'s approved.';

    public const REVIEW_FAILED = 'We couldn\'t submit your review. Please try again.';

    /**
     * The "Your plan" section, or null when it has nothing to say: no plan and
     * nothing on sale, or an answer that couldn't be read. A change that just
     * failed (`$result` "error") always shows.
     *
     * `none` is true only when BD said there's no plan, `offers` when there's
     * one to buy.
     *
     * @param  array<string, mixed>|null  $response
     * @return array{plan: ?array<string, mixed>, none: bool, offers: bool, failed: bool}|null
     */
    public static function planSection(?array $response, ?string $result = null): ?array
    {
        $plan = self::plan($response, $result);
        $offers = is_array($response['offerings'] ?? null) && $response['offerings'] !== [];
        $failed = $result === 'error';

        return $plan || $offers || $failed
            ? ['plan' => $plan, 'none' => $response !== null && ! $plan, 'offers' => $offers, 'failed' => $failed]
            : null;
    }

    /**
     * The customer's plan, or null when they have none (or it couldn't be read).
     *
     * `hasAccess` decides, never `status`: a lifetime plan has no period to
     * end, and a cancelled one runs until the paid period does. `$result` is
     * what the last change did ("cancelled" | "resumed"); it wins over the
     * stored answer, which lags until the payment provider confirms.
     *
     * @param  array<string, mixed>|null  $response
     * @return array{name: string, badge: string, active: bool, text: string, intent: ?string, button: ?string}|null
     */
    public static function plan(?array $response, ?string $result = null): ?array
    {
        $plan = $response['subscription'] ?? null;
        if (! is_array($plan) || ($plan['hasAccess'] ?? false) !== true) {
            return null;
        }
        $name = self::text($plan['plan']['name'] ?? null) ?? 'Subscription';
        if (($plan['type'] ?? null) === 'lifetime') {
            return [
                'name' => $name, 'badge' => 'Active', 'active' => true,
                'text' => 'Yours for good. Nothing renews.', 'intent' => null, 'button' => null,
            ];
        }
        $ending = match ($result) {
            'cancelled' => true,
            'resumed' => false,
            default => ($plan['cancelledButActive'] ?? false) === true,
        };
        $until = self::date($plan['expiresAt'] ?? null);

        return $ending ? [
            'name' => $name, 'badge' => 'Cancelled', 'active' => false,
            'text' => 'It won\'t renew. You keep everything'.($until ? " until {$until}" : '').'.',
            'intent' => 'resume', 'button' => 'Keep my plan',
        ] : [
            'name' => $name, 'badge' => 'Active', 'active' => true,
            'text' => $until ? "Renews {$until}." : 'Renews automatically.',
            'intent' => 'cancel', 'button' => 'Cancel plan',
        ];
    }

    /**
     * The customer's jobs, current ones apart from finished ones. Null when
     * they couldn't be loaded, which isn't the same as having none.
     *
     * @param  array<string, mixed>|null  $work
     * @return array{unlinked: bool, current: list<array<string, mixed>>, past: list<array<string, mixed>>}|null
     */
    public static function work(?array $work): ?array
    {
        if ($work === null) {
            return null;
        }
        $sorted = ['unlinked' => ($work['unlinked'] ?? false) === true, 'current' => [], 'past' => []];
        foreach (is_array($work['jobs'] ?? null) ? $work['jobs'] : [] as $job) {
            if (is_array($job)) {
                $card = self::job($job);
                $sorted[$card['completed'] ? 'past' : 'current'][] = $card;
            }
        }

        return $sorted;
    }

    /**
     * @param  array<string, mixed>  $job
     * @return array{id: string, name: string, completed: bool, badge: string, line: string}
     */
    private static function job(array $job): array
    {
        $completed = self::text($job['statusCompletedAt'] ?? null) !== null;
        $line = [self::status($job['status'] ?? null)];
        if ($done = self::date($job['statusCompletedAt'] ?? null)) {
            $line[] = "Completed {$done}";
        } elseif ($started = self::date($job['startDate'] ?? null)) {
            $line[] = "Started {$started}";
        }
        if (! $completed && $due = self::date($job['dueDate'] ?? null)) {
            $line[] = "Due {$due}";
        }

        return [
            'id' => (string) ($job['id'] ?? ''),
            'name' => self::text($job['name'] ?? null) ?? 'Service job',
            'completed' => $completed,
            'badge' => $completed ? 'Completed' : 'In progress',
            'line' => implode(' · ', array_filter($line)),
        ];
    }

    /** "in_progress" reads "In Progress". */
    public static function status(mixed $status): string
    {
        $words = is_string($status) ? trim((string) preg_replace('/[_-]+/', ' ', $status)) : '';

        return ucwords($words);
    }

    /** "Sep 3, 2026", or null for a date that isn't one. */
    public static function date(mixed $iso): ?string
    {
        return Reviews::date($iso) ?: null;
    }

    /**
     * A review from the account page, checked: Reviews::check(), and the job
     * it's about when it's about one.
     *
     * @param  array<string, mixed>  $input
     * @return array{ok: true, review: array<string, mixed>}|array{ok: false, error: string}
     */
    public static function review(array $input): array
    {
        $checked = Reviews::check($input);
        $jobId = self::text($input['jobId'] ?? null);
        if (! $checked['ok'] || $jobId === null) {
            return $checked;
        }
        if (! preg_match('/^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/iD', $jobId)) {
            return ['ok' => false, 'error' => 'We couldn\'t find that job. Reload the page and try again.'];
        }

        return ['ok' => true, 'review' => [...$checked['review'], 'jobId' => $jobId]];
    }

    private static function text(mixed $value): ?string
    {
        return is_string($value) && trim($value) !== '' ? trim($value) : null;
    }
}

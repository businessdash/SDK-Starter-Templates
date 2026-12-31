<?php

namespace App\Bd;

/**
 * The business's own logos, as the dashboard has them. `<x-bd-logo>` draws one.
 *
 * Read through the cache under `bd:marketing`, so a logo changed in the
 * dashboard shows here within BD_CACHE_TTL seconds, with no deploy.
 */
final class BrandLogo
{
    /** Which logos stand in for one that isn't set, nearest first. */
    private const ORDER = [
        'app' => ['orgIcon', 'faviconUrl', 'companyLogoUrl', 'logoUrl'],
        'company' => ['companyLogoUrl', 'logoUrl', 'orgIcon'],
        'website' => ['logoUrl', 'companyLogoUrl', 'orgIcon'],
    ];

    /** @return array<string, mixed> */
    public static function branding(): array
    {
        return Bd::remember('branding', ['bd:marketing'], fn (Client $bd) => $bd->marketing()->branding(), []);
    }

    /**
     * `app` is the square one (Settings → Organization), `company` the company
     * profile's, `website` this site's. Only https: a logo shouldn't be
     * changeable on the way.
     *
     * @param  array<string, mixed>  $branding
     */
    public static function url(array $branding, string $kind = 'company'): ?string
    {
        foreach (self::ORDER[$kind] ?? self::ORDER['company'] as $field) {
            $url = $branding[$field] ?? null;
            if (is_string($url) && preg_match('#^https://[^/\s]+#i', $url)) {
                return $url;
            }
        }

        return null;
    }

    /** @param  array<string, mixed>  $branding */
    public static function name(array $branding): string
    {
        foreach (['orgName', 'siteName'] as $field) {
            if (is_string($branding[$field] ?? null) && $branding[$field] !== '') {
                return $branding[$field];
            }
        }

        return 'Logo';
    }
}

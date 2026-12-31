<?php

namespace App\Support;

/**
 * A post cut at its forms: `splitPostForms` from the JavaScript SDK, for HTML
 * that `PostHtml::safe` rebuilt (so it's well nested, with double quotes).
 *
 * A form in a post is only a marker, `<div class="bd-form-embed bd-form--SLUG">`
 * with a link in it. One inside a quote or a list stays the link it is there.
 */
class PostForms
{
    private const VOID = ['br', 'hr', 'img', 'input', 'source', 'wbr'];

    /**
     * @return list<array{kind: 'html', html: string}|array{kind: 'form', slug: string, name: string, url: ?string}>
     */
    public static function split(string $html): array
    {
        $parts = [];
        $push = static function (string $piece) use (&$parts): void {
            if (trim($piece) !== '') {
                $parts[] = ['kind' => 'html', 'html' => $piece];
            }
        };
        $from = 0;
        $depth = 0;
        $open = null;
        preg_match_all('/<(\/?)([a-z][a-z0-9]*)((?:[^>"]|"[^"]*")*)>/', $html, $tags, PREG_SET_ORDER | PREG_OFFSET_CAPTURE);
        foreach ($tags as $tag) {
            [$whole, $at] = $tag[0];
            $name = $tag[2][0];
            if (in_array($name, self::VOID, true)) {
                continue;
            }
            if ($tag[1][0] === '') {
                if ($depth === 0 && $name === 'div') {
                    $open = ['start' => $at, 'inner' => $at + strlen($whole), 'attributes' => $tag[3][0]];
                }
                $depth++;

                continue;
            }
            $depth = max(0, $depth - 1);
            if ($depth > 0 || $open === null) {
                continue;
            }
            $form = self::read($open['attributes'], substr($html, $open['inner'], $at - $open['inner']));
            if ($form !== null) {
                $push(substr($html, $from, $open['start'] - $from));
                $parts[] = $form;
                $from = $at + strlen($whole);
            }
            $open = null;
        }
        $push(substr($html, $from));

        return $parts;
    }

    /** @return array{kind: 'form', slug: string, name: string, url: ?string}|null */
    private static function read(string $attributes, string $inner): ?array
    {
        $classes = preg_split('/\s+/', self::attribute($attributes, 'class')) ?: [];
        if (! in_array('bd-form-embed', $classes, true)) {
            return null;
        }
        $slug = '';
        foreach ($classes as $class) {
            if (str_starts_with($class, 'bd-form--')) {
                $slug = rawurldecode(substr($class, strlen('bd-form--')));
                break;
            }
        }
        if ($slug === '') {
            return null;
        }
        $url = preg_match('/<a\b((?:[^>"]|"[^"]*")*)>/', $inner, $link) === 1 ? self::attribute($link[1], 'href') : '';

        return [
            'kind' => 'form',
            'slug' => $slug,
            'name' => trim(preg_replace('/\s+/', ' ', self::decode(preg_replace('/<[^>]*>/', '', $inner)))),
            'url' => preg_match('/^https?:\/\//i', $url) === 1 ? $url : null,
        ];
    }

    private static function attribute(string $attributes, string $name): string
    {
        return preg_match('/(?:^|\s)'.$name.'="([^"]*)"/', $attributes, $match) === 1 ? self::decode($match[1]) : '';
    }

    private static function decode(string $value): string
    {
        return html_entity_decode($value, ENT_QUOTES | ENT_HTML5, 'UTF-8');
    }
}

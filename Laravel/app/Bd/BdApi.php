<?php

namespace App\Bd;

use App\Bd\Api\Groups;
use stdClass;

/**
 * Every call the JS SDK makes, as decoded JSON arrays.
 *
 *     $api = $client->api(sessionToken: $token);
 *     $invoices = $api->customerPortal()->listInvoices(query: ['unpaid' => 'true']);
 *     $job = $api->customerPortal()->getJob($jobId);
 *
 * The methods are generated from the JS SDK (`app/Bd/Api/`) and keep its
 * names: `customerPortal()->listInvoices()` here is
 * `client.customerPortal.listInvoices()` there, so its docs apply. This server
 * holds a secret key, so every call is included, staff ones too.
 *
 * Prefer a typed resource (`$client->portal(...)`, `$client->storefront()`, …)
 * where one exists. This is the layer that guarantees nothing is missing.
 *
 * Pass the tokens the calls need and each call sends the right header:
 * `sessionToken` for anything about a signed-in customer, `cartVisitor` for an
 * anonymous shopper's cart, `portalOrganizationId` to pick one company's
 * portal, `visitorKey` for the consent banner, `donorToken` (the
 * `bd_donor_token` in a donor's emailed link) for their monthly gifts.
 */
final class BdApi
{
    use Groups;

    /** The customer headers a call sends, as the JS SDK names them. */
    private const HEADERS = [
        'session' => 'X-BD-Session-Token',
        'cartVisitor' => 'X-BD-Cart-Visitor',
        'portalOrg' => 'X-BD-Customer-Portal-Org',
        'visitorKey' => 'x-bd-visitor',
        'authSession' => 'x-bd-session',
        'donorToken' => 'x-bd-donor-token',
    ];

    public function __construct(
        public readonly Client $client,
        public readonly ?string $sessionToken = null,
        public readonly ?string $cartVisitor = null,
        public readonly ?string $portalOrganizationId = null,
        public readonly ?string $visitorKey = null,
        public readonly ?string $donorToken = null,
    ) {}

    /** The site id, escaped for a path. Not `site()`: that is a JS SDK group. */
    public function siteSegment(): string
    {
        return rawurlencode($this->client->siteId());
    }

    /**
     * @param  array<string, mixed>  $query
     * @param  array<string, mixed>|null  $body
     * @param  list<string>  $headers  kinds from HEADERS
     * @return array<mixed>
     */
    public function send(
        string $method,
        string $path,
        array $query = [],
        ?array $body = null,
        array $headers = [],
    ): array {
        $out = [];
        foreach ($headers as $kind) {
            $value = match ($kind) {
                'session', 'authSession' => $this->sessionToken,
                'cartVisitor' => $this->cartVisitor,
                'portalOrg' => $this->portalOrganizationId,
                'visitorKey' => $this->visitorKey,
                'donorToken' => $this->donorToken,
            };
            if ($value !== null && $value !== '') {
                $out[self::HEADERS[$kind]] = $value;
            }
        }

        // An empty PHP array encodes as `[]`, and the server reads a body as
        // an object, so an empty one goes as `{}`.
        $json = $body === [] ? new stdClass : $body;

        return $this->client->request($method, $path, $query, $json, $out);
    }
}

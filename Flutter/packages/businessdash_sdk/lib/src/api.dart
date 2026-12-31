import 'client.dart';

part 'endpoints.generated.dart';

/// Every call the JS SDK makes, as decoded JSON.
///
/// ```dart
/// final api = client.api(sessionToken: session.token);
/// final invoices = await api.customerPortal.listInvoices(query: {'unpaid': 'true'});
/// final job = await api.customerPortal.getJob(jobId);
/// ```
///
/// The methods are generated from the JS SDK (`endpoints.generated.dart`) and
/// keep its names: `api.customerPortal.listInvoices` here is
/// `client.customerPortal.listInvoices` there, so its docs apply. Only the
/// calls a publishable key may make are included, because that is the only
/// key an app can hold.
///
/// Prefer a typed resource (`client.portal(...)`, `client.storefront`, …)
/// where one exists. This is the layer that guarantees nothing is missing.
///
/// Pass the tokens the calls need and each call sends the right header:
/// [sessionToken] for anything about a signed-in customer, [cartVisitor] for
/// an anonymous shopper's cart, [portalOrganizationId] to pick one company's
/// portal, [visitorKey] for the consent banner, [donorToken] (the
/// `bd_donor_token` in a donor's emailed link) for their monthly gifts.
class BdApi {
  const BdApi(
    this.client, {
    this.sessionToken,
    this.cartVisitor,
    this.portalOrganizationId,
    this.visitorKey,
    this.donorToken,
  });

  final BdClient client;
  final String? sessionToken;
  final String? cartVisitor;
  final String? portalOrganizationId;
  final String? visitorKey;
  final String? donorToken;

  String get _siteSegment => _segment(client.siteId);

  Map<String, String> _headers(List<_H> kinds) => {
        for (final kind in kinds)
          if (_value(kind) case final value?) _name(kind): value,
      };

  String? _value(_H kind) => switch (kind) {
        _H.session || _H.authSession => sessionToken,
        _H.cartVisitor => cartVisitor,
        _H.portalOrg => portalOrganizationId,
        _H.visitorKey => visitorKey,
        _H.donorToken => donorToken,
      };

  static String _name(_H kind) => switch (kind) {
        _H.session => 'X-BD-Session-Token',
        _H.cartVisitor => 'X-BD-Cart-Visitor',
        _H.portalOrg => 'X-BD-Customer-Portal-Org',
        _H.visitorKey => 'x-bd-visitor',
        _H.authSession => 'x-bd-session',
        _H.donorToken => 'x-bd-donor-token',
      };

  Future<Map<String, dynamic>> _send(
    String method,
    String path, {
    Map<String, String?> query = const {},
    Object? body,
    List<_H> headers = const [],
  }) async {
    final decoded = await client.sendJson(
      method,
      path,
      query: query,
      body: body,
      headers: _headers(headers),
    );
    return decoded is Map<String, dynamic> ? decoded : <String, dynamic>{};
  }

  Future<List<dynamic>> _sendList(
    String method,
    String path, {
    Map<String, String?> query = const {},
    Object? body,
    List<_H> headers = const [],
  }) async {
    final decoded = await client.sendJson(
      method,
      path,
      query: query,
      body: body,
      headers: _headers(headers),
    );
    return decoded is List ? decoded : const [];
  }
}

/// The customer headers a call sends, as the JS SDK names them.
enum _H { session, cartVisitor, portalOrg, visitorKey, authSession, donorToken }

String _segment(String value) => Uri.encodeComponent(value);

/// Every call the JS SDK makes. See [BdApi].
extension BdClientApi on BdClient {
  BdApi api({
    String? sessionToken,
    String? cartVisitor,
    String? portalOrganizationId,
    String? visitorKey,
    String? donorToken,
  }) =>
      BdApi(
        this,
        sessionToken: sessionToken,
        cartVisitor: cartVisitor,
        portalOrganizationId: portalOrganizationId,
        visitorKey: visitorKey,
        donorToken: donorToken,
      );
}

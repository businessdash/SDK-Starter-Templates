import 'dart:convert';

import 'package:businessdash_sdk/businessdash_sdk.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:test/test.dart';

({BdClient client, List<http.Request> requests}) makeClient([
  String body = '{"ok":true}',
]) {
  final requests = <http.Request>[];
  final client = BdClient(
    host: Uri.parse('https://www.businessdash.us'),
    publishableKey: 'pk_test',
    siteId: 'site-123',
    httpClient: MockClient((request) async {
      requests.add(request);
      return http.Response(body, 200, headers: {
        'content-type': 'application/json',
      });
    }),
  );
  return (client: client, requests: requests);
}

void main() {
  group('client.api', () {
    test('site routes fill in the site and take a query', () async {
      final stub = makeClient();
      await stub.client
          .api()
          .scheduling
          .getAvailableSlots('intro', query: {'from': 'a', 'to': 'b'});

      final request = stub.requests.single;
      expect(request.method, 'GET');
      expect(request.url.path,
          '/api/package/v1/sites/site-123/scheduling/event-types/intro/slots');
      expect(request.url.queryParameters, {'from': 'a', 'to': 'b'});
    });

    test('portal calls send the session and the company', () async {
      final stub = makeClient();
      await stub.client
          .api(sessionToken: 'tok', portalOrganizationId: 'org-9')
          .customerPortal
          .getJob('job-1');

      final request = stub.requests.single;
      expect(request.url.path, endsWith('/customer-portal/jobs/job-1'));
      expect(request.headers['X-BD-Session-Token'], 'tok');
      expect(request.headers['X-BD-Customer-Portal-Org'], 'org-9');
    });

    test('cart calls send the visitor and the body', () async {
      final stub = makeClient();
      await stub.client
          .api(cartVisitor: 'v1')
          .cart
          .addItem(body: {'variantId': 'x', 'quantity': 2});

      final request = stub.requests.single;
      expect(request.method, 'POST');
      expect(request.headers['X-BD-Cart-Visitor'], 'v1');
      // No session given, so none is sent.
      expect(request.headers.containsKey('X-BD-Session-Token'), isFalse);
      expect(jsonDecode(request.body), {'variantId': 'x', 'quantity': 2});
    });

    test('a body left out goes as an empty object', () async {
      final stub = makeClient();
      await stub.client
          .api(sessionToken: 'tok')
          .customerPortal
          .unsubscribePush();

      final request = stub.requests.single;
      expect(request.method, 'DELETE');
      expect(request.body, '{}');
    });

    test('consent and sign-in use their own headers', () async {
      final stub = makeClient();
      await stub.client.api(visitorKey: 'vk').consent.get();
      await stub.client.api(sessionToken: 'tok').customerAuth.deleteAccount();

      expect(stub.requests.first.headers['x-bd-visitor'], 'vk');
      expect(stub.requests.last.headers['x-bd-session'], 'tok');
    });

    test('a list comes back as a list', () async {
      final stub = makeClient('[{"orgId":"o1"},{"orgId":"o2"}]');
      final orgs = await stub.client
          .api(sessionToken: 'tok')
          .customerPortal
          .myOtherCustomerOrgs();
      expect(orgs, hasLength(2));

      // The typed portal method reads it too; it used to see an empty map.
      final typed = await stub.client.portal('tok').otherOrgs();
      expect(typed.map((o) => o['orgId']), ['o1', 'o2']);
    });

    test('the access gate still throws', () async {
      final stub = makeClient(
          '{"available":false,"reason":"plan_required","message":"Upgrade"}');
      await expectLater(
        stub.client.api().storefront.listProducts(),
        throwsA(isA<BdAccessRejectedException>()),
      );
    });
  });
}

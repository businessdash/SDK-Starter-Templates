import 'dart:convert';

import 'package:businessdash_sdk/businessdash_sdk.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:test/test.dart';

({BdClient client, List<http.Request> requests}) makeClient(String body) {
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

String pathOf(http.Request r) =>
    r.url.path.replaceFirst('/api/package/v1/', '');

void main() {
  group('notification preferences', () {
    test('shipping settings are read with the session', () async {
      final stub = makeClient(
          '{"exists":true,"smsEvents":{"order.delivered":true},"phoneVerified":true}');
      final prefs =
          await stub.client.portal('tok').shippingNotificationPreferences();

      expect(prefs['phoneVerified'], isTrue);
      expect(stub.requests.single.method, 'GET');
      expect(pathOf(stub.requests.single), 'notifications/preferences');
      expect(stub.requests.single.headers['X-BD-Session-Token'], 'tok');
    });

    test('shipping updates are a sparse PATCH; clear sends null', () async {
      final stub = makeClient('{"ok":true}');
      await stub.client.portal('tok').updateShippingNotificationPreferences(
            smsEvents: {'order.shipped': true},
            phoneNumber: const SettingChange.set('+15558675309'),
            webhookUrl: SettingChange.clear,
          );

      final request = stub.requests.single;
      expect(request.method, 'PATCH');
      final sent = jsonDecode(request.body) as Map<String, dynamic>;
      expect(sent['smsEvents'], {'order.shipped': true});
      expect(sent['phoneNumber'], '+15558675309');
      expect(sent.containsKey('webhookUrl'), isTrue);
      expect(sent['webhookUrl'], isNull);
      // Left out means "keep what's saved", so it isn't sent at all.
      expect(sent.containsKey('emailAddress'), isFalse);
      expect(sent.containsKey('emailEvents'), isFalse);
    });

    test('portal matrix and verification use their routes', () async {
      final stub = makeClient('{"ok":true}');
      final portal = stub.client.portal('tok', organizationId: 'org-9');
      await portal.updateNotificationPreferences({
        'marketing': {'sms': false},
      });
      await portal.startVerification(
          kind: 'phone', destination: '+15558675309');
      await portal.confirmVerification('123456');

      expect(stub.requests.map(pathOf), [
        'customer-portal/notification-preferences',
        'notifications/preferences/verify',
        'notifications/preferences/verify/confirm',
      ]);
      expect(
        stub.requests.every((r) => r.headers['X-BD-Session-Token'] == 'tok'),
        isTrue,
      );
      expect(
          stub.requests.first.headers['X-BD-Customer-Portal-Org'], 'org-9');
    });
  });
}

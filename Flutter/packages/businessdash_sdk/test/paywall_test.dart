import 'dart:async';

import 'package:businessdash_sdk/businessdash_sdk.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:test/test.dart';

const _allowed = PaywallAccess.allowed();
const _signIn = PaywallAccess.blocked(PaywallBlock.signIn);
const _upgrade = PaywallAccess.blocked(PaywallBlock.upgrade);
const _unavailable = PaywallAccess.blocked(PaywallBlock.unavailable);

void main() {
  group('asking BD', () {
    var status = 200;
    var body = '{"allowed":true,"reason":"plan"}';
    final asked = <http.Request>[];
    final client = BdClient(
      host: Uri.parse('https://bd.test'),
      publishableKey: 'pk_test',
      siteId: 's1',
      httpClient: MockClient((request) async {
        asked.add(request);
        return http.Response(body, status);
      }),
    );

    test('only a true from BD opens it', () async {
      expect(
          await client.paywall('pro', 'tok', organizationId: 'org'), _allowed);
      expect(await client.paywall(null, 'tok'), _allowed);
      expect(asked.map((request) => request.url.queryParameters), [
        {'name': 'pro'},
        <String, String>{}
      ]);
      expect(asked.first.url.path, '/api/package/v1/customer-portal/paywall');
      expect(asked.first.headers['X-BD-Session-Token'], 'tok');
      expect(asked.first.headers['X-BD-Customer-Portal-Org'], 'org');
      body = '{"allowed":false,"reason":"upgrade"}';
      expect(await client.paywall('pro', 'tok'), _upgrade);
      for (body in [
        '{"allowed":"true"}',
        '{"allowed":1}',
        '{}',
        '[]',
        '<html>'
      ]) {
        expect(await client.paywall('pro', 'tok'), _unavailable, reason: body);
      }
    });

    test('signed out asks nothing; an old session signs in; failures close',
        () async {
      asked.clear();
      body = '{}';
      expect(await client.paywall('pro', null), _signIn);
      expect(await client.paywall('pro', ' '), _signIn);
      expect(asked, isEmpty);
      status = 401;
      expect(await client.paywall('pro', 'tok'), _signIn);
      status = 500;
      expect(await client.paywall('pro', 'tok'), _unavailable);
    });
  });

  group("the app's memory", () {
    late DateTime clock;
    late int loads;
    late PaywallAccess answer;
    late PaywallStore store;
    setUp(() {
      clock = DateTime(2026);
      loads = 0;
      answer = _allowed;
      store = PaywallStore((_) async {
        loads++;
        return answer;
      }, now: () => clock);
    });

    test('a yes is kept five minutes, and a no never', () async {
      answer = _upgrade;
      await store.check('pro');
      answer = _allowed;
      expect(await store.check('pro'), _allowed);
      expect(loads, 2);
      clock = clock.add(PaywallStore.keep - const Duration(seconds: 1));
      await store.check('pro');
      store.recheck();
      expect(loads, 2);
      clock = clock.add(const Duration(seconds: 1));
      answer = _upgrade;
      expect(await store.check('pro'), _upgrade);
    });

    test('coming back to the app asks again about a no', () async {
      answer = _upgrade;
      await store.check(null);
      answer = _allowed;
      store.recheck();
      await pumpEventQueue();
      expect(store[null], _allowed);
    });

    test("a call that throws stays closed, but takes nothing off the screen",
        () async {
      var fails = true;
      store = PaywallStore(
          (_) async => fails ? throw StateError('offline') : _allowed,
          now: () => clock);
      expect(await store.check('pro'), _unavailable);
      fails = false;
      expect(await store.check('pro'), _allowed);
      fails = true;
      clock = clock.add(PaywallStore.keep);
      expect(await store.check('pro'), _allowed);
    });

    test('two asks share one call, and an answer after sign-out is dropped',
        () async {
      final reply = Completer<PaywallAccess>();
      var changes = 0;
      store = PaywallStore((_) {
        loads++;
        return reply.future;
      }, onChange: () => changes++);
      final first = store.check('pro');
      final second = store.check('pro');
      expect(loads, 1);
      store.clear();
      reply.complete(_allowed);
      expect(await first, _unavailable);
      expect(await second, _unavailable);
      expect(store['pro'], isNull);
      expect(changes, 0);
    });
  });
}

import 'dart:convert';
import 'dart:typed_data';

import 'package:businessdash_sdk/businessdash_sdk.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:test/test.dart';

const _json = {'content-type': 'application/json'};

String _answer(Object? standing, {bool open = true}) => jsonEncode({
      'program': {
        'key': 'my-beta',
        'kind': 'beta',
        'name': 'My beta',
        'description': null,
        'isOpen': open,
        'roles': [
          {'key': 'tester', 'label': 'Tester'}
        ],
      },
      'standing': standing,
    });

BdClient _client(MockClientHandler handler) => BdClient(
      host: Uri.parse('https://bd.test'),
      publishableKey: 'pk_test',
      siteId: 'site-1',
      httpClient: MockClient(handler),
    );

class _Disk implements BdLogoStore {
  final files = <String, Uint8List>{};

  @override
  Future<Uint8List?> read(String name) async => files[name];
  @override
  Future<void> write(String name, Uint8List bytes) async => files[name] = bytes;
  @override
  Future<void> delete(String name) async => files.remove(name);
}

/// The dashboard as the cache sees it: which logos there are, and the pictures.
class _Dashboard {
  Map<String, String>? branding = {};
  Map<String, String> pictures = {};
  final asked = <String>[];

  late final client = _client((_) async {
    asked.add('branding');
    final now = branding;
    if (now == null) throw http.ClientException('offline');
    return http.Response(jsonEncode(now), 200, headers: _json);
  });

  BdLogoCache cache(BdLogoStore? store) => BdLogoCache(
        store: store,
        httpClient: MockClient((request) async {
          final picture = pictures['${request.url}'];
          final status = picture == null
              ? 404
              : request.headers['If-None-Match'] == picture
                  ? 304
                  : 200;
          expect(request.headers.keys.map((k) => k.toLowerCase()),
              isNot(contains('authorization')));
          asked.add('${request.url.pathSegments.last} $status');
          return http.Response(status == 200 ? picture! : '', status,
              headers: {'content-type': 'image/png', 'etag': picture ?? ''});
        }),
      );
}

String? _shown(BdLogoCache cache, BdLogoKind kind) =>
    switch (cache.bytes(kind, 'site-1')) {
      final bytes? => utf8.decode(bytes),
      _ => null,
    };

void main() {
  group('beta sign-up', () {
    test('reads a program signed out', () async {
      late http.Request sent;
      final answer = await _client((request) async {
        sent = request;
        return http.Response(_answer(null), 200, headers: _json);
      }).accessProgram('my-beta');
      expect(answer.program.name, 'My beta');
      expect(answer.program.roles.single.key, 'tester');
      expect(answer.canApply, isFalse);
      expect(sent.url.path, '/api/package/v1/auth/access/my-beta');
      expect(sent.headers.containsKey('x-bd-session'), isFalse);
    });

    test('an expired session reads as signed out', () async {
      var asked = 0;
      final answer = await _client((request) async {
        asked++;
        return request.headers.containsKey('x-bd-session')
            ? http.Response('{"error":"session_token_invalid"}', 401,
                headers: _json)
            : http.Response(_answer(null), 200, headers: _json);
      }).accessProgram('my-beta', sessionToken: 'old');
      expect(answer.standing, isNull);
      expect(asked, 2);
    });

    test("applies with the customer's session", () async {
      late http.Request sent;
      final answer = await _client((request) async {
        sent = request;
        return http.Response(
            _answer({
              'status': 'approved',
              'role': 'tester',
              'appliedAt': null,
              'links': {'testflight': 'https://testflight.apple.com/join/x'},
            }),
            200,
            headers: _json);
      }).applyForAccess('my-beta',
          sessionToken: 'tok', role: 'tester', note: 'Hello');
      expect(answer.standing!.isApproved, isTrue);
      expect(
          answer.standing!.links['testflight']!.host, 'testflight.apple.com');
      expect(sent.method, 'POST');
      expect(sent.headers['x-bd-session'], 'tok');
      expect(jsonDecode(sent.body), {'role': 'tester', 'note': 'Hello'});
    });

    test("a closed program or an earlier request can't be applied to",
        () async {
      Future<bool> canApply(String status, {bool open = true}) async =>
          (await _client((_) async => http.Response(
                  _answer({'status': status}, open: open), 200,
                  headers: _json)).accessProgram('b', sessionToken: 't'))
              .canApply;
      expect(await canApply('none'), isTrue);
      expect(await canApply('none', open: false), isFalse);
      expect(await canApply('pending'), isFalse);
    });
  });

  group('logos', () {
    test('a logo changed in the dashboard replaces the one kept', () async {
      final dashboard = _Dashboard()
        ..branding = {'orgIcon': 'https://f.test/a.png'}
        ..pictures = {
          'https://f.test/a.png': 'old',
          'https://f.test/b.png': 'new'
        };
      final disk = _Disk();
      final cache = dashboard.cache(disk);
      expect(await cache.refresh(dashboard.client), isTrue);
      expect(_shown(cache, BdLogoKind.app), 'old');

      dashboard.branding = {'orgIcon': 'https://f.test/b.png'};
      expect(await cache.refresh(dashboard.client), isFalse,
          reason: 'five minutes apart');
      expect(await cache.refresh(dashboard.client, ifOlderThan: Duration.zero),
          isTrue);
      expect(_shown(cache, BdLogoKind.app), 'new');
      expect(disk.files, hasLength(2), reason: 'the index and one picture');
    });

    test('is there at the next launch, with no connection', () async {
      final dashboard = _Dashboard()
        ..branding = {'orgIcon': 'https://f.test/a.png', 'orgName': 'Acme'}
        ..pictures = {'https://f.test/a.png': 'kept'};
      final disk = _Disk();
      await dashboard.cache(disk).refresh(dashboard.client);

      dashboard.branding = null;
      final next = dashboard.cache(disk);
      await next.open('site-1');
      expect(_shown(next, BdLogoKind.app), 'kept');
      expect(next.branding('site-1')?.name, 'Acme');
      expect(await next.refresh(dashboard.client, ifOlderThan: Duration.zero),
          isFalse);
      expect(_shown(next, BdLogoKind.app), 'kept');
    });

    test("keeps the old one when the new one doesn't arrive", () async {
      final dashboard = _Dashboard()
        ..branding = {'orgIcon': 'https://f.test/a.png'}
        ..pictures = {'https://f.test/a.png': 'old'};
      final cache = dashboard.cache(null);
      await cache.refresh(dashboard.client);
      dashboard.branding = {'orgIcon': 'https://f.test/missing.png'};
      await cache.refresh(dashboard.client, ifOlderThan: Duration.zero);
      expect(_shown(cache, BdLogoKind.app), 'old');
    });

    test('logos asked for together are one request', () async {
      final dashboard = _Dashboard()
        ..branding = {'orgIcon': 'https://f.test/a.png'}
        ..pictures = {'https://f.test/a.png': 'a'};
      final cache = dashboard.cache(null);
      await Future.wait([
        cache.refresh(dashboard.client),
        cache.refresh(dashboard.client),
        cache.refresh(dashboard.client),
      ]);
      expect(dashboard.asked, ['branding', 'a.png 200']);
    });

    test('falls back to the nearest logo, and only over https', () {
      const branding = BdBranding(
          companyLogoUrl: 'http://f.test/plain.png',
          logoUrl: 'https://f.test/site.png');
      expect(
          '${branding.urlFor(BdLogoKind.company)}', 'https://f.test/site.png');
      expect(const BdBranding().urlFor(BdLogoKind.app), isNull);
    });
  });
}

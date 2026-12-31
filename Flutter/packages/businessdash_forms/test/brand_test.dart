import 'dart:convert';

import 'package:businessdash_forms/businessdash_forms.dart';
import 'package:businessdash_sdk/businessdash_sdk.dart';
// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';

// One transparent pixel.
final _png = base64Decode(
    'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=');

void main() {
  testWidgets('shows the logo once the dashboard has answered', (tester) async {
    final client = BdClient(
      host: Uri.parse('https://bd.test'),
      publishableKey: 'pk_test',
      siteId: 'site-1',
      httpClient: MockClient((_) async => http.Response(
          '{"orgName":"Acme","orgIcon":"https://f.test/a.png"}', 200,
          headers: {'content-type': 'application/json'})),
    );
    final cache = BdLogoCache(
        httpClient: MockClient((_) async => http.Response.bytes(_png, 200,
            headers: {'content-type': 'image/png'})));
    await tester.pumpWidget(MaterialApp(
      home: BdLogos(
        client: client,
        cache: cache,
        child: const BdLogo(BdLogoKind.app, placeholder: Text('Acme Bakery')),
      ),
    ));
    expect(find.text('Acme Bakery'), findsOneWidget);
    await tester.pumpAndSettle();
    expect(find.text('Acme Bakery'), findsNothing);
    expect(find.bySemanticsLabel('Acme'), findsOneWidget);
  });

  testWidgets(
      "covers the app until it's ready, and lifts without restarting it",
      (tester) async {
    Widget app(bool loading) =>
        MaterialApp(home: BdLoadingScreen(loading: loading, child: const _Counted()));
    _Counted.starts = 0;
    await tester.pumpWidget(app(true));
    expect(find.bySemanticsLabel('Loading'), findsOneWidget);
    expect(find.bySemanticsLabel('Shop'), findsNothing);
    await tester.pumpWidget(app(false));
    await tester.pumpAndSettle();
    expect(find.bySemanticsLabel('Loading'), findsNothing);
    expect(find.bySemanticsLabel('Shop'), findsOneWidget);
    expect(_Counted.starts, 1);
  });

  testWidgets('never keeps someone out for long', (tester) async {
    await tester.pumpWidget(
        const MaterialApp(home: BdLoadingScreen(loading: true, child: Text('Shop'))));
    await tester.pump(const Duration(seconds: 4));
    await tester.pump(const Duration(seconds: 1));
    await tester.pump();
    expect(find.bySemanticsLabel('Loading'), findsNothing);
    expect(find.bySemanticsLabel('Shop'), findsOneWidget);
  });
}

class _Counted extends StatefulWidget {
  const _Counted();
  static int starts = 0;
  @override
  State<_Counted> createState() => _CountedState();
}

class _CountedState extends State<_Counted> {
  @override
  void initState() {
    super.initState();
    _Counted.starts++;
  }

  @override
  Widget build(BuildContext context) => const Text('Shop');
}

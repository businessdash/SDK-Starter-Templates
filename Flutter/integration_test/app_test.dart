import 'package:bd_starter/main.dart' as app;
// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:integration_test/integration_test.dart';

/// The whole app, on a simulator, an emulator or a phone:
///
///     flutter test integration_test
void main() {
  IntegrationTestWidgetsFlutterBinding.ensureInitialized();

  testWidgets('opens on the shop and switches tabs', (tester) async {
    app.main();
    // Under the loading screen for four seconds at most.
    for (var i = 0; i < 50 && find.text('Shop').evaluate().isEmpty; i++) {
      await tester.pump(const Duration(milliseconds: 200));
    }
    expect(find.text('Shop'), findsWidgets);
    // The loading screen fades out over it.
    await tester.pump(const Duration(seconds: 1));

    await tester.tap(find.text('Blog').last);
    await tester.pump(const Duration(seconds: 1));
    final tabs = tester.widget<NavigationBar>(find.byType(NavigationBar));
    expect(tabs.selectedIndex, 2);
    expect(tester.takeException(), isNull);
  });
}

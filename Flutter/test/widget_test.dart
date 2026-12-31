import 'package:bd_starter/main.dart' as app;
// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:shared_preferences/shared_preferences.dart';

void main() {
  testWidgets('opens on the shop and switches tabs', (tester) async {
    SharedPreferences.setMockInitialValues({});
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

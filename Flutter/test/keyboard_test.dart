import 'package:bd_starter/main.dart';
import 'package:bd_starter/ui/app_state.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  testWidgets('a page makes room for the keyboard once', (tester) async {
    tester.view.devicePixelRatio = 1;
    tester.view.physicalSize = const Size(400, 800);
    addTearDown(tester.view.reset);
    final state = AppState()..tab = AppTab.account;
    await tester.pumpWidget(BdStarterApp(visitorToken: 'v', state: state));

    tester.view.viewInsets = const FakeViewPadding(bottom: 300);
    await tester.pumpAndSettle();

    // The page's own Scaffold is already above the keyboard, so nothing in it
    // is told about the keyboard again.
    final page = tester.element(find.widgetWithText(AppBar, 'Account'));
    expect(MediaQuery.viewInsetsOf(page).bottom, 0);
    expect(tester.getRect(find.byType(Scaffold).last).bottom,
        lessThanOrEqualTo(500));
  });
}

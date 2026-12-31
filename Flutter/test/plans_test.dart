import 'dart:convert';

import 'package:bd_starter/main.dart' show BdStarterApp;
import 'package:bd_starter/ui/app_state.dart';
import 'package:bd_starter/ui/bd_scope.dart';
import 'package:bd_starter/ui/members_page.dart';
import 'package:bd_starter/ui/plan_parts.dart';
import 'package:bd_starter/ui/plans_page.dart';
import 'package:businessdash_forms/businessdash_forms.dart'
    show BdSignIn, BdSignInSession, BdSignInUser;
import 'package:businessdash_sdk/businessdash_sdk.dart';
// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';

const _plans = 'subscriptions';
const _held = 'customer-portal/subscription';
const _checkout = 'subscriptions/p1/checkout';
const _paywall = 'customer-portal/paywall';
const _onlyMembers = 'This page is only for customers with a plan.';

final _session = BdSignInSession(
  user: const BdSignInUser(id: 'u1', email: 'ada@example.com'),
  expiresAt: '2099-01-01T00:00:00Z',
  organizationId: 'org-1',
  sessionToken: 'tok-1',
);

/// The Plans and Members pages, and what opens them, against a BD that answers
/// by path.
void main() {
  late Map<String, (int, Object)> answers;
  late List<http.Request> sent;
  late List<String> opened;
  late AppState state;
  late BdClient client;

  setUp(() {
    sent = [];
    opened = [];
    answers = {
      _plans: (
        200,
        {
          'items': [
            {
              'id': 'p1',
              'name': 'Gold',
              'isFeatured': true,
              'trialDays': 7,
              'features': [
                {'text': 'Everything', 'comingSoon': false},
                {'text': 'Phone help', 'comingSoon': true},
              ],
              'prices': [
                {
                  'id': 'm',
                  'label': 'Monthly',
                  'kind': 'recurring',
                  'interval': 'month',
                  'intervalCount': 1,
                  'amountCents': 2500,
                  'currency': 'USD',
                  'isDefault': true,
                  'promotion': {'description': 'Half off for 3 months'},
                },
                {
                  'id': 'y',
                  'label': 'Annual',
                  'kind': 'recurring',
                  'interval': 'year',
                  'intervalCount': 1,
                  'amountCents': 25000,
                  'currency': 'USD',
                },
                {
                  'id': 'l',
                  'label': 'Lifetime',
                  'kind': 'one_time',
                  'amountCents': 90000,
                  'currency': 'USD',
                },
              ],
            }
          ]
        }
      ),
      _held: (200, {'subscription': null, 'offerings': <Object>[]}),
      _checkout: (
        200,
        {'sessionId': 'cs', 'stripeUrl': 'https://checkout.stripe.com/x'}
      ),
      _paywall: (200, {'allowed': false, 'reason': 'upgrade'}),
    };
    client = BdClient(
      host: Uri.parse('https://bd.test'),
      publishableKey: 'pk_test',
      siteId: 'site-1',
      httpClient: MockClient((request) async {
        sent.add(request);
        final path = request.url.path.split('/api/package/v1/').last;
        final (status, body) = answers[path] ?? (404, <String, Object>{});
        return http.Response(jsonEncode(body), status,
            headers: {'content-type': 'application/json'});
      }),
    );
  });

  const gold = {
    'subscription': {
      'hasAccess': true,
      'cancelledButActive': false,
      'expiresAt': null,
      'plan': {'name': 'Gold'}
    }
  };

  void tall(WidgetTester tester, [Size size = const Size(400, 3000)]) {
    tester.view.physicalSize = size;
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.reset);
  }

  Future<void> show(WidgetTester tester,
      {Widget? page,
      bool keys = true,
      bool signedIn = true,
      PlanCheckout checkout = PlanCheckout.browser}) async {
    tall(tester);
    state = AppState(client: keys ? client : null, planCheckout: checkout);
    if (signedIn) state.session = _session;
    await tester.pumpWidget(MaterialApp(
      builder: (context, child) => AppScope(
        state: state,
        child: BdScope(
            client: keys ? client : null,
            visitorToken: 'visitor-1',
            child: child!),
      ),
      home: page ?? PlansPage(openCheckout: (url) async => opened.add(url)),
    ));
    await tester.pumpAndSettle();
  }

  Future<void> tap(WidgetTester tester, String text) async {
    await tester.tap(find.text(text).last);
    await tester.pumpAndSettle();
  }

  Iterable<http.Request> checkouts() =>
      sent.where((request) => request.url.path.endsWith('/checkout'));

  testWidgets("sample plans stand in without keys, and can't be bought",
      (tester) async {
    await show(tester, keys: false, checkout: PlanCheckout.off);
    expect(
        find.text(
            'These are sample plans. Publish yours in Business Dash under Store, then Plans, and they appear here.'),
        findsOneWidget);
    for (final button
        in tester.widgetList<FilledButton>(find.byType(FilledButton))) {
      expect(button.onPressed, isNull);
    }
    expect(find.text('Sample'), findsNWidgets(3));
    expect(find.text(r'$49.00/month'), findsOneWidget);
    await tap(tester, 'Yearly');
    expect(find.text(r'$490.00/year'), findsOneWidget);
    expect(find.text(r'$999.00 once'), findsOneWidget);
    expect(find.text('Compare plans'), findsOneWidget);
  });

  testWidgets('samples stand in for an empty list, and never for an outage',
      (tester) async {
    final good = answers[_plans]!;
    answers[_plans] = (500, <String, Object>{});
    await show(tester);
    expect(find.text("Couldn't load the plans."), findsOneWidget);
    expect(find.text('Pro'), findsNothing);
    answers[_plans] = good;
    await tap(tester, 'Try again');
    expect(find.text('Gold'), findsOneWidget);
    answers[_plans] = (200, {'items': <Object>[]});
    await show(tester, page: PlansPage(key: UniqueKey()));
    expect(find.text('Sample'), findsNWidgets(3));
  });

  testWidgets('the yearly price is bought as the customer, then the plan shows',
      (tester) async {
    await show(tester);
    for (final text in [
      r'$25.00/month',
      'Half off for 3 months',
      '7-day free trial',
      'Coming soon',
      r'Lifetime: $900.00 once',
    ]) {
      expect(find.text(text), findsOneWidget, reason: text);
    }
    await tap(tester, 'Yearly');
    await tap(tester, 'Choose Gold');
    expect(opened, ['https://checkout.stripe.com/x']);
    final request = checkouts().single;
    expect(request.headers['X-BD-Session-Token'], 'tok-1');
    expect(jsonDecode(request.body), {
      'priceId': 'y',
      'successUrl':
          'bdstarter://plans/success?session_id={CHECKOUT_SESSION_ID}',
      'cancelUrl': 'bdstarter://plans/cancel',
    });

    await tap(tester, "I've completed checkout");
    expect(
        find.textContaining("We don't see your payment yet."), findsOneWidget);
    answers[_held] = (200, gold);
    // Back in the app.
    tester.binding.handleAppLifecycleStateChanged(AppLifecycleState.inactive);
    tester.binding.handleAppLifecycleStateChanged(AppLifecycleState.resumed);
    await tester.pumpAndSettle();
    expect(find.text('Your plan: Gold'), findsOneWidget);
    expect(find.text("I've completed checkout"), findsNothing);
    expect(state.plansBought, 1);
  });

  testWidgets('a lifetime price has its own button', (tester) async {
    await show(tester);
    await tap(tester, 'Choose Lifetime');
    expect(jsonDecode(checkouts().single.body), containsPair('priceId', 'l'));
  });

  testWidgets('an expired sign-in says so, and nothing opens', (tester) async {
    answers[_checkout] = (401, {'message': 'auth'});
    await show(tester);
    await tap(tester, 'Choose Gold');
    expect(
        find.text('Your sign-in has expired. Sign in again to choose a plan.'),
        findsOneWidget);
    expect(opened, isEmpty);
  });

  testWidgets("with checkout off there's no price and nothing to buy",
      (tester) async {
    await show(tester, checkout: PlanCheckout.off);
    expect(find.text("Plans can't be bought in this app."), findsOneWidget);
    expect(find.text('Everything'), findsOneWidget);
    for (final part in [r'$', 'Choose', 'Monthly', 'free trial', 'Half off']) {
      expect(find.textContaining(part), findsNothing, reason: part);
    }
    expect(find.byType(FilledButton), findsNothing);
  });

  testWidgets('cards are one column on a phone and side by side on a tablet',
      (tester) async {
    await show(tester, keys: false);
    Offset at(String name) => tester.getTopLeft(find.text(name).first);
    expect(at('Pro').dx, at('Starter').dx);
    tester.view.physicalSize = const Size(320, 3000);
    await tester.pumpAndSettle();
    expect(tester.takeException(), isNull);
    tester.view.physicalSize = const Size(820, 3000);
    await tester.pumpAndSettle();
    expect(at('Lifetime').dy, at('Starter').dy);
    expect(at('Lifetime').dx, greaterThan(at('Starter').dx));
  });

  testWidgets('the comparison says Coming soon, not included', (tester) async {
    SubscriptionPlan plan(String name, {required bool soon}) =>
        SubscriptionPlan.fromJson({
          'id': name,
          'name': name,
          'prices': <Object>[],
          'features': [
            {'text': 'Phone help', 'comingSoon': soon}
          ],
        });
    final page =
        PlanPage.of([plan('Now', soon: false), plan('Later', soon: true)]);
    await tester.pumpWidget(
        MaterialApp(home: Scaffold(body: PlanComparison(page: page))));
    expect(find.bySemanticsLabel('Included in Now'), findsOneWidget);
    expect(find.bySemanticsLabel('Included in Later'), findsNothing);
    expect(find.text('Coming soon'), findsOneWidget);
  });

  testWidgets('signed out, choosing a plan goes to sign in and remembers why',
      (tester) async {
    await show(tester, signedIn: false);
    await tap(tester, 'Sign in to choose');
    expect(state.tab, AppTab.account);
    expect(state.takeAfterSignIn(), isNotNull);
    expect(state.takeAfterSignIn(), isNull);
    expect(checkouts(), isEmpty);
  });

  testWidgets('members: without a plan it opens the plans, with one it opens',
      (tester) async {
    await show(tester, page: const MembersPage());
    expect(find.text('This is part of a paid plan'), findsOneWidget);
    expect(find.text(_onlyMembers), findsNothing);
    final asks = sent.length;
    await tester.pump(const Duration(seconds: 5));
    expect(sent.length, asks, reason: 'a no is not asked about over and over');
    await tap(tester, 'See plans');
    expect(find.byType(PlansPage), findsOneWidget);
    // They pay: no signing out and in again.
    answers[_paywall] = (200, {'allowed': true, 'reason': 'plan'});
    state.planBought();
    tester.state<NavigatorState>(find.byType(Navigator)).pop();
    await tester.pumpAndSettle();
    expect(find.text(_onlyMembers), findsOneWidget);
    // Signing out closes it again.
    state.session = null;
    await tester.pumpAndSettle();
    expect(find.text('Sign in to see this'), findsOneWidget);
    expect(find.text(_onlyMembers), findsNothing);
  });

  testWidgets("members stays closed when BD can't say, and Try again asks",
      (tester) async {
    answers[_paywall] = (500, <String, Object>{});
    await show(tester, page: const MembersPage());
    expect(find.text("We couldn't check your plan"), findsOneWidget);
    answers[_paywall] = (200, {'allowed': true, 'reason': 'plan'});
    await tap(tester, 'Try again');
    expect(find.text('Welcome, member'), findsOneWidget);
  });

  testWidgets('the shop and the account open the plans, and coming back asks',
      (tester) async {
    tall(tester, const Size(400, 900));
    state = AppState(client: client);
    await tester.pumpWidget(
        BdStarterApp(visitorToken: 'v', state: state, client: client));
    await tester.pumpAndSettle();
    await tap(tester, 'Plans');
    expect(find.byType(PlansPage), findsOneWidget);
    await tester.pageBack();
    await tester.pumpAndSettle();
    state.tab = AppTab.account;
    await tester.pump(const Duration(seconds: 1));
    expect(find.byType(BdSignIn), findsNothing, reason: 'built without BD_PK');
    await tap(tester, 'Members');
    expect(find.text('Sign in to see this'), findsOneWidget);
    state.session = _session;
    await tester.pumpAndSettle();
    expect(find.text('This is part of a paid plan'), findsOneWidget);
    answers[_paywall] = (200, {'allowed': true, 'reason': 'plan'});
    tester.binding.handleAppLifecycleStateChanged(AppLifecycleState.inactive);
    tester.binding.handleAppLifecycleStateChanged(AppLifecycleState.resumed);
    await tester.pumpAndSettle();
    expect(find.text(_onlyMembers), findsOneWidget);
  });
}

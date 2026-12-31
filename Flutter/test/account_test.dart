import 'dart:convert';

import 'package:bd_starter/ui/account_page.dart';
import 'package:bd_starter/ui/account_parts.dart';
import 'package:bd_starter/ui/app_state.dart';
import 'package:bd_starter/ui/bd_scope.dart';
import 'package:businessdash_forms/businessdash_forms.dart'
    show BdSignInSession, BdSignInUser;
import 'package:businessdash_sdk/businessdash_sdk.dart';
// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';

const _work = 'customer-portal/work';
const _plan = 'customer-portal/subscription';
const _cancel = 'customer-portal/subscription/cancel';
const _reviews = 'customer-portal/reviews';

BdSignInSession _session(String token) => BdSignInSession(
      user: const BdSignInUser(id: 'u1', email: 'ada@example.com'),
      expiresAt: '2099-01-01T00:00:00Z',
      organizationId: 'org-1',
      sessionToken: token,
    );

/// The signed-in Account screen's jobs and plan, against a BD that answers by
/// path.
void main() {
  late Map<String, (int, Object)> answers;
  late List<(String, Object?)> sent;
  late AppState state;

  setUp(() {
    sent = [];
    answers = {
      _work: (
        200,
        {
          'unlinked': false,
          'jobs': [
            {
              'id': 'job-1',
              'name': 'Gutters',
              'status': 'in_progress',
              'startDate': '2026-09-03T00:00:00Z'
            },
            {
              'id': 'job-2',
              'name': 'Roof',
              'status': 'done',
              'statusCompletedAt': '2026-08-07T00:00:00Z'
            },
          ],
        }
      ),
      _plan: (
        200,
        {
          'subscription': {
            'hasAccess': true,
            'cancelledButActive': false,
            'expiresAt': null,
            'plan': {'name': 'Gold'}
          },
        }
      ),
      _cancel: (200, {'cancelAtPeriodEnd': true}),
      _reviews: (200, {'id': 'r1', 'status': 'pending'}),
    };
  });

  Future<void> show(WidgetTester tester, {Key? key, Widget? page}) async {
    final client = BdClient(
      host: Uri.parse('https://bd.test'),
      publishableKey: 'pk_test',
      siteId: 'site-1',
      httpClient: MockClient((request) async {
        final path = request.url.path.split('/api/package/v1/').last;
        sent.add(
            (path, request.body.isEmpty ? null : jsonDecode(request.body)));
        final (status, body) = answers[path]!;
        return http.Response(jsonEncode(body), status,
            headers: {'content-type': 'application/json'});
      }),
    );
    await tester.pumpWidget(MaterialApp(
      builder: (context, child) => AppScope(
          state: state,
          child: BdScope(
              client: client, visitorToken: 'visitor-1', child: child!)),
      home: page ??
          Scaffold(
              key: key,
              body: SingleChildScrollView(
                  child: AccountDashboard(client: client))),
    ));
    await tester.pumpAndSettle();
  }

  Future<void> start(WidgetTester tester) async {
    tester.view.physicalSize = const Size(1280, 4000);
    tester.view.devicePixelRatio = 2;
    addTearDown(tester.view.reset);
    state = AppState()..session = _session('tok-1');
    await show(tester);
  }

  Future<void> tap(WidgetTester tester, String text) async {
    await tester.tap(find.text(text).first);
    await tester.pumpAndSettle();
  }

  List<Object?> bodies(String path) => [
        for (final (to, body) in sent)
          if (to == path) body
      ];

  testWidgets('current and past jobs, and a plan cancelled then kept',
      (tester) async {
    await start(tester);
    expect(find.text('Current jobs'), findsOneWidget);
    expect(find.text('Past jobs'), findsOneWidget);
    expect(find.text('In Progress · Started Sep 3, 2026'), findsOneWidget);
    expect(find.text('Done · Completed Aug 7, 2026'), findsOneWidget);
    await tap(tester, 'Cancel plan');
    expect(find.text("It won't renew. You keep everything."), findsOneWidget);
    // Leaving the tab and coming back reads BD's old status; the change holds.
    await show(tester, key: UniqueKey());
    expect(find.text('Cancelled'), findsOneWidget);
    await tap(tester, 'Keep my plan');
    expect(find.text('Renews automatically.'), findsOneWidget);
    expect(bodies(_cancel), [
      {'resume': false},
      {'resume': true}
    ]);
    // The next customer starts from what BD says.
    state.planChange = PlanChange.cancelled;
    state.session = _session('tok-2');
    await tester.pumpAndSettle();
    expect(find.text('Active'), findsOneWidget);
  });

  testWidgets("a job's review carries the job; a refused one isn't a success",
      (tester) async {
    answers[_reviews] = (500, <String, Object>{});
    await start(tester);
    await tap(tester, 'Leave a review');
    await tester.enterText(find.byType(TextField).last, 'Lovely');
    await tap(tester, 'Send review');
    expect(find.text(AccountText.reviewSent), findsNothing);
    expect(find.text('Send review'), findsOneWidget);
    answers[_reviews] = (200, {'id': 'r1'});
    await tap(tester, 'Send review');
    expect(find.text(AccountText.reviewSent), findsOneWidget);
    expect(bodies(_reviews).last,
        {'rating': 5, 'body': 'Lovely', 'jobId': 'job-1'});
  });

  testWidgets('a plan change BD refuses says so', (tester) async {
    answers[_cancel] = (500, <String, Object>{});
    await start(tester);
    await tap(tester, 'Cancel plan');
    expect(find.text(AccountText.planFailed), findsOneWidget);
    expect(find.text('Active'), findsOneWidget);
  });

  testWidgets("jobs that can't load say so, and an unread plan says nothing",
      (tester) async {
    answers[_work] = (500, <String, Object>{});
    answers[_plan] = (500, <String, Object>{});
    await start(tester);
    expect(find.text(AccountText.jobsFailed), findsOneWidget);
    expect(find.text('Your plan'), findsNothing);
  });

  testWidgets('without a plan, the section shows only with plans on sale',
      (tester) async {
    answers[_plan] = (200, {'subscription': null, 'offerings': <Object>[]});
    await start(tester);
    expect(find.text('Your plan'), findsNothing);
    answers[_plan] = (
      200,
      {
        'subscription': null,
        'offerings': [
          {'id': 'p1', 'name': 'Gold'}
        ]
      }
    );
    await show(tester, key: UniqueKey());
    expect(find.text(AccountText.noPlan), findsOneWidget);
  });

  testWidgets('an unlinked customer is told so', (tester) async {
    answers[_work] = (200, {'unlinked': true, 'jobs': <Object>[]});
    await start(tester);
    expect(find.text(AccountText.unlinked), findsOneWidget);
  });

  testWidgets('the whole page: who it is, the plan and jobs, then delete',
      (tester) async {
    await start(tester);
    await show(tester,
        page:
            const AccountPage(host: 'https://bd.test', publishableKey: 'pk_t'));
    for (final text in [
      'My account',
      AccountText.intro,
      'Sign out',
      'Your plan',
      'Current jobs',
      'My todos',
      'Delete my account',
    ]) {
      expect(find.text(text), findsOneWidget, reason: text);
    }
  });
}

import 'dart:convert';

import 'package:bd_starter/ui/bd_scope.dart';
import 'package:bd_starter/ui/chat_page.dart';
import 'package:businessdash_sdk/businessdash_sdk.dart';
// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';

const _session = '6f1d3c1e-6a53-4c39-9f0b-2d0a7f6f3b11';

void main() {
  late List<http.Request> requests;
  late List<Map<String, Object?>> thread;
  late bool down;

  void say(String role) {
    final n = thread.length;
    thread.add({
      'id': 'm$n',
      'role': role,
      'content': 'Message $n',
      'createdAt': DateTime.utc(2026, 12, 30, 12, 0, n).toIso8601String(),
    });
  }

  Future<http.Response> bd(http.Request request) async {
    requests.add(request);
    Object body = {};
    if (down) return http.Response('{}', 503);
    if (request.url.path.endsWith('chatbot/persisted-session')) {
      body = {'sessionId': _session};
    } else if (request.method == 'POST') {
      say('visitor');
    } else {
      final since = request.url.queryParameters['since'];
      body = {
        'messages': [
          for (final m in thread)
            if (since == null ||
                (m['createdAt']! as String).compareTo(since) > 0)
              m
        ],
      };
    }
    return http.Response(jsonEncode(body), 200,
        headers: {'content-type': 'application/json'});
  }

  Future<void> open(WidgetTester tester) async {
    await tester.pumpWidget(MaterialApp(
      home: BdScope(
        client: BdClient(
            host: Uri.parse('https://bd.test'),
            publishableKey: 'pk_test',
            siteId: 'site-1',
            httpClient: MockClient(bd)),
        visitorToken: 'visitor-token',
        child: const ChatPage(),
      ),
    ));
    await tester.pump(const Duration(milliseconds: 50));
    await tester.pump(const Duration(milliseconds: 50));
  }

  /// Past the wait between two polls, and the page closed so none is left.
  Future<void> nextPoll(WidgetTester tester) async {
    await tester.pump(const Duration(seconds: 5));
    await tester.pump(const Duration(milliseconds: 50));
  }

  Future<void> close(WidgetTester tester) async {
    await tester.pumpWidget(const SizedBox());
    await tester.pump(const Duration(seconds: 20));
  }

  setUp(() {
    requests = [];
    thread = [];
    down = false;
    for (var i = 0; i < 40; i++) {
      say('bot');
    }
  });

  testWidgets('it opens on the newest message and follows new ones',
      (tester) async {
    await open(tester);
    expect(find.text('Message 39').hitTestable(), findsOneWidget);
    expect(find.text('Message 0'), findsNothing);

    say('bot');
    await nextPoll(tester);
    expect(find.text('Message 40').hitTestable(), findsOneWidget);

    // Reading back, then sending: down to the newest again, each shown once.
    await tester.drag(find.byType(ListView), const Offset(0, 900));
    await tester.pump();
    expect(find.text('Message 40').hitTestable(), findsNothing);
    await tester.enterText(find.byType(TextField), 'Hello');
    await tester.tap(find.byIcon(Icons.send));
    await tester.pump(const Duration(milliseconds: 50));
    await nextPoll(tester);
    expect(find.text('Message 41').hitTestable(), findsOneWidget);
    expect(find.text('Message 40'), findsOneWidget);
    await close(tester);
  });

  testWidgets('it reads and sends with the session BD answers with',
      (tester) async {
    await open(tester);
    await tester.enterText(find.byType(TextField), 'Hello');
    await tester.tap(find.byIcon(Icons.send));
    await tester.pump(const Duration(milliseconds: 50));

    final start = requests.first;
    expect(start.url.path, endsWith('chatbot/persisted-session'));
    expect(jsonDecode(start.body), {'visitorToken': 'visitor-token'});
    final read = requests.firstWhere((r) => r.method == 'GET');
    expect(read.url.queryParameters['sessionId'], _session);
    final sent = jsonDecode(requests.last.body) as Map<String, dynamic>;
    expect(sent['sessionId'], _session);
    expect(sent['content'], 'Hello');
    await close(tester);
  });

  testWidgets('when BD is down it offers another try, and keeps your words',
      (tester) async {
    down = true;
    await open(tester);
    expect(find.text("We couldn't open the chat."), findsOneWidget);

    down = false;
    await tester.tap(find.text('Try again'));
    await tester.pump(const Duration(milliseconds: 50));
    await tester.pump(const Duration(milliseconds: 50));
    expect(find.text('Message 39'), findsOneWidget);

    down = true;
    await tester.enterText(find.byType(TextField), 'Hello');
    await tester.tap(find.byIcon(Icons.send));
    await tester.pump(const Duration(milliseconds: 50));
    expect(find.text("That didn't send. Please try again."), findsOneWidget);
    expect(find.text('Hello'), findsOneWidget);
    await close(tester);
  });
}

// ignore: deprecated_member_use
import 'package:flutter/material.dart';

import 'layout.dart';
import 'paywall.dart';

/// A page for customers with a plan. `null` lets any plan in; put a plan's key
/// there ('pro') to ask for that one.
///
/// These words ship inside the app, so they aren't secret. Load anything
/// private from a server that checks the customer's plan.
class MembersPage extends StatelessWidget {
  const MembersPage({super.key});

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Members')),
        body: SingleChildScrollView(
          padding: pageInsets(context, EdgeInsets.zero),
          child: Center(
            child: Paywall(
              null,
              page: (_) => const MembersPage(),
              builder: (context) => Padding(
                padding: const EdgeInsets.all(24),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  spacing: 12,
                  children: [
                    Text('Welcome, member',
                        style: Theme.of(context).textTheme.headlineSmall),
                    const Text('This page is only for customers with a plan.'),
                    const Text(
                        "To change what's here, or which plan opens it, edit members_page.dart."),
                  ],
                ),
              ),
            ),
          ),
        ),
      );
}

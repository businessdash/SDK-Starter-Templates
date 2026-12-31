import 'package:businessdash_sdk/businessdash_sdk.dart';
// ignore: deprecated_member_use
import 'package:flutter/material.dart';

import 'app_state.dart';
import 'plans_page.dart';

/// [builder] for customers who have [name], and for everyone else why not and
/// what to do about it. [name] is a plan's key, an unlock's name, or null for
/// any plan. Everything on screen that asks shares one answer.
///
/// ```dart
/// Paywall('pro', page: (_) => const ReportPage(), builder: (_) => const Report())
/// ```
///
/// It only decides what to draw. Anything built into the app can be read by
/// whoever has the phone, so load private content from a server that checks.
class Paywall extends StatefulWidget {
  const Paywall(this.name,
      {super.key, required this.page, required this.builder});

  final String? name;

  /// The page to come back to after signing in.
  final WidgetBuilder page;
  final WidgetBuilder builder;

  @override
  State<Paywall> createState() => _PaywallState();
}

class _PaywallState extends State<Paywall> {
  /// Who and what was last asked about. A no isn't kept, so asking on every
  /// rebuild would never stop.
  (String?, String?)? _asked;

  void _ask(AppState app) {
    final about = (app.sessionToken, widget.name);
    if (about == _asked) return;
    _asked = about;
    app.paywall.check(widget.name);
  }

  @override
  void didUpdateWidget(Paywall old) {
    super.didUpdateWidget(old);
    _ask(AppScope.read(context));
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    _ask(AppScope.of(context));
  }

  @override
  Widget build(BuildContext context) {
    final app = AppScope.of(context);
    final access = app.paywall[widget.name];
    if (access == null) {
      return const Padding(
        padding: EdgeInsets.all(24),
        child: Center(child: CircularProgressIndicator()),
      );
    }
    final reason = access.blocked;
    if (reason == null) return widget.builder(context);
    return PaywallNotice(
      reason: reason,
      onAction: () => switch (reason) {
        PaywallBlock.signIn => app.signInFor(context, widget.page),
        PaywallBlock.upgrade => Navigator.of(context)
            .push(MaterialPageRoute<void>(builder: (_) => const PlansPage())),
        PaywallBlock.unavailable => app.paywall.recheck(),
      },
    );
  }
}

class PaywallNotice extends StatelessWidget {
  const PaywallNotice(
      {super.key, required this.reason, required this.onAction});

  final PaywallBlock reason;
  final VoidCallback onAction;

  @override
  Widget build(BuildContext context) => Padding(
        padding: const EdgeInsets.all(24),
        child: Column(
          spacing: 12,
          children: [
            Semantics(
              header: true,
              child: Text(reason.title,
                  style: Theme.of(context).textTheme.titleLarge,
                  textAlign: TextAlign.center),
            ),
            Text(reason.body, textAlign: TextAlign.center),
            FilledButton(onPressed: onAction, child: Text(reason.action)),
          ],
        ),
      );
}

import 'package:businessdash_sdk/businessdash_sdk.dart';
// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_web_auth_2/flutter_web_auth_2.dart';

import 'account_page.dart' show bdCallbackScheme;
import 'app_state.dart';
import 'bd_scope.dart';
import 'plan_parts.dart';
import 'shop_parts.dart';
import 'store_parts.dart';

/// Stripe's page in the browser. Finishes when the customer is back in the
/// app, whether they paid or closed it.
Future<void> _openInBrowser(String url) async {
  // Nothing to pay: it's already the way back to the app.
  if (url.startsWith('$bdCallbackScheme:')) return;
  try {
    await FlutterWebAuth2.authenticate(
        url: url, callbackUrlScheme: bdCallbackScheme);
  } on PlatformException catch (error) {
    if (error.code != 'CANCELED') rethrow;
  }
}

/// The plans a customer can choose from, fed by Store, then Plans in Business
/// Dash. Until the first one is published it shows made-up ones, labelled as
/// samples, whose buttons do nothing.
///
/// It's laid out from the parts in plan_parts.dart. Payment happens on Stripe's
/// page in the browser, and only when `BD_PLAN_CHECKOUT` allows it.
class PlansPage extends StatefulWidget {
  const PlansPage({super.key, this.openCheckout = _openInBrowser});

  final Future<void> Function(String url) openCheckout;

  @override
  State<PlansPage> createState() => _PlansPageState();
}

class _PlansPageState extends State<PlansPage> {
  static const _checkoutFailed =
      "We couldn't start checkout. Please try again.";

  bool _started = false;
  BdClient? _client;
  String? _token;

  /// Null while loading, and when it failed. Empty shows the made-up plans.
  List<SubscriptionPlan>? _published;
  Object? _error;
  PlanPeriod _period = PlanPeriod.month;

  /// The plan the signed-in customer has now.
  PlanSummary? _held;
  String? _busyPlanId;

  /// Checkout was opened, so "I've completed checkout" makes sense.
  bool _awaitingPayment = false;
  String? _note;

  late final AppLifecycleListener _lifecycle;

  @override
  void initState() {
    super.initState();
    // Back from the browser: the payment may have gone through.
    _lifecycle = AppLifecycleListener(onResume: () {
      if (_awaitingPayment) _refreshHeld();
    });
  }

  @override
  void dispose() {
    _lifecycle.dispose();
    super.dispose();
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    final client = BdScope.of(context).client;
    final token = AppScope.of(context).sessionToken;
    if (!_started || client != _client) {
      _client = client;
      _load();
    }
    if (!_started || token != _token) {
      // Another customer, or nobody: forget the last one's plan.
      _token = token;
      _held = null;
      _awaitingPayment = false;
      _note = null;
      _refreshHeld();
    }
    _started = true;
  }

  Future<void> _load() async {
    final client = _client;
    if (client == null) {
      // Without keys there's nothing to ask for, so the samples show.
      _published = const [];
      return;
    }
    List<SubscriptionPlan>? published;
    Object? problem;
    try {
      published = await client.subscriptionPlans();
    } catch (error) {
      problem = error;
    }
    if (!mounted || client != _client) return;
    setState(() {
      _published = published;
      _error = problem;
    });
  }

  void _retry() {
    setState(() => _error = null);
    _load();
  }

  Future<void> _refreshHeld() async {
    final client = _client;
    final token = _token;
    if (client == null || token == null) return;
    final app = AppScope.read(context);
    final Map<String, dynamic> reply;
    try {
      reply = await client
          .portal(token, organizationId: app.organizationId)
          .subscription();
    } catch (_) {
      // Unreadable is not "no plan": keep what was known.
      return;
    }
    if (!mounted || token != _token) return;
    final now = PlanSummary.from(reply);
    final bought = _awaitingPayment &&
        now != null &&
        (now.name != _held?.name || now.note != _held?.note);
    setState(() {
      _held = now;
      if (bought) {
        _awaitingPayment = false;
        _note = null;
      }
    });
    if (bought) app.planBought();
  }

  /// The customer says they've paid. BD decides, never the app.
  Future<void> _checkPayment() async {
    await _refreshHeld();
    if (!mounted || !_awaitingPayment) return;
    setState(() => _note =
        "We don't see your payment yet. It can take a minute, so please check again shortly.");
  }

  Future<void> _choose(String planId, String priceId) async {
    final app = AppScope.read(context);
    final client = _client;
    final token = _token;
    // The made-up plans can't be bought, whatever a button says.
    if (client == null ||
        (_published?.isEmpty ?? true) ||
        app.planCheckout != PlanCheckout.browser ||
        _busyPlanId != null) {
      return;
    }
    if (token == null) {
      app.signInFor(context, (_) => const PlansPage());
      return;
    }
    setState(() {
      _busyPlanId = planId;
      _note = null;
    });
    String? problem;
    try {
      final session = await client.startPlanCheckout(
        planId,
        priceId: priceId,
        // Stripe substitutes the real id for the placeholder.
        successUrl:
            '$bdCallbackScheme://plans/success?session_id={CHECKOUT_SESSION_ID}',
        cancelUrl: '$bdCallbackScheme://plans/cancel',
        sessionToken: token,
      );
      if (!mounted || token != _token) return;
      _awaitingPayment = true;
      try {
        await widget.openCheckout(session.stripeUrl);
        await _refreshHeld();
      } catch (_) {
        _awaitingPayment = false;
        problem = _checkoutFailed;
      }
    } on BdHttpException catch (error) {
      problem = error.status == 401
          ? 'Your sign-in has expired. Sign in again to choose a plan.'
          // A plan already held, a price just withdrawn: BD says why.
          : bdProblem(error, _checkoutFailed);
    } catch (error) {
      problem = bdProblem(error, _checkoutFailed);
    } finally {
      if (mounted) {
        setState(() {
          _busyPlanId = null;
          if (problem != null && token == _token) _note = problem;
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Plans')),
        body: switch ((_published, _error)) {
          (final published?, _) => _plans(context, published),
          (null, null) => const Center(child: CircularProgressIndicator()),
          (null, final error?) => StoreNotice(
              error is BdException && error.isUnavailable
                  ? 'The plans are temporarily unavailable.'
                  : "Couldn't load the plans.",
              action:
                  TextButton(onPressed: _retry, child: const Text('Try again')),
            ),
        },
      );

  Widget _plans(BuildContext context, List<SubscriptionPlan> published) {
    final app = AppScope.of(context);
    final page = PlanPage.of(published, period: _period);
    final sells = page.isSample || app.planCheckout == PlanCheckout.browser;
    final held = _held;
    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: SafeArea(
        top: false,
        child: Center(
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 1100),
            child: Column(
              spacing: 20,
              children: [
                PlansHeader(sells: sells),
                if (held != null) HeldPlanBanner(plan: held),
                if (page.isSample) const SamplePlansNotice(),
                if (!sells) PlansNotSoldHere(signedIn: app.signedIn),
                if (sells && page.switches)
                  PlanPeriodPicker(
                    period: page.period,
                    onSelect: (period) => setState(() => _period = period),
                  ),
                PlanCards(
                  page: page,
                  sells: sells,
                  signedIn: app.signedIn,
                  busyPlanId: _busyPlanId,
                  onChoose: _choose,
                ),
                if (_note case final note?)
                  Text(note, textAlign: TextAlign.center),
                if (_awaitingPayment)
                  OutlinedButton(
                    onPressed: _checkPayment,
                    child: const Text("I've completed checkout"),
                  ),
                if (page.plans.length > 1 && page.comparison.isNotEmpty)
                  PlanComparison(page: page),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

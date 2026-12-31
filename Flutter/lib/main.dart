import 'dart:math';

import 'package:businessdash_forms/businessdash_forms.dart';
import 'package:businessdash_sdk/businessdash_sdk.dart';
// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:shared_preferences/shared_preferences.dart';

// [bd:devicestore]
import 'device_store/device_store.dart';
// [/bd:devicestore]
import 'ui/account_page.dart';
import 'ui/app_state.dart';
import 'ui/bd_scope.dart';
import 'ui/blog_page.dart';
import 'ui/cart_page.dart';
import 'ui/chat_page.dart';
import 'ui/form_page.dart';
import 'ui/logo_store.dart';
import 'ui/quiz_page.dart';
import 'ui/storefront_page.dart';

/// Configuration comes from `--dart-define`, not a `.env` file — there is no
/// env in an APK or IPA, and dart-defines are compiled in, which is exactly
/// what an app credential is.
///
///     flutter run \
///       --dart-define=BD_SITE_ID=… \
///       --dart-define=BD_PK=pk_… \
///       --dart-define=BD_FORM=contact   # optional: the Form tab's live form
///       --dart-define=BD_QUIZ=onboarding   # optional: the Quiz tab's practice quiz
///       --dart-define=BD_SITE_URL=https://…   # optional: a product's "Copy link"
///       --dart-define=BD_OAUTH_PROVIDERS=google,apple,discord   # optional: sign-in buttons
///       --dart-define=BD_PLAN_CHECKOUT=browser   # optional: sell plans (see below)
const _host =
    String.fromEnvironment('BD_HOST', defaultValue: 'https://businessdash.us');
const _siteId = String.fromEnvironment('BD_SITE_ID');
const _publishableKey = String.fromEnvironment('BD_PK');
const _form = String.fromEnvironment('BD_FORM');
const _quiz = String.fromEnvironment('BD_QUIZ');

/// Whether customers can buy a plan from the app: `browser` opens checkout in
/// the browser, `off` doesn't sell them. Google Play and Apple limit selling
/// digital plans outside their own billing. On iOS, `browser` suits a copy you
/// hand out yourself, or one sold only in the US App Store. Check the store's
/// current rules before you turn it on.
const _planCheckout =
    String.fromEnvironment('BD_PLAN_CHECKOUT', defaultValue: 'off');

void main() {
  WidgetsFlutterBinding.ensureInitialized();
  runApp(_Start(_open()));
}

/// The business's logos, kept on the device and current with the dashboard.
final _logos = BdLogoCache(store: logoStore());

/// Null when unconfigured. Every screen falls back rather than crashing:
/// `flutter run` on a fresh clone should still launch.
final _client = (_siteId.isEmpty || _publishableKey.isEmpty)
    ? null
    : BdClient(
        host: Uri.parse(_host),
        publishableKey: _publishableKey,
        siteId: _siteId,
      );

/// What this device kept from last time, and the logo the loading screen shows.
Future<BdStarterApp> _open() async {
  SharedPreferences? prefs;
  try {
    prefs = await SharedPreferences.getInstance();
  } on Exception {
    // No storage: the cart and saved lists last until the app closes.
  }
  return BdStarterApp(
      client: _client,
      visitorToken: _visitorToken(prefs),
      state: AppState(
        prefs: prefs,
        client: _client,
        planCheckout: PlanCheckout.parse(_planCheckout),
        // [bd:devicestore]
        deviceStore: BdDeviceStore.open(),
        // [/bd:devicestore]
      ));
}

/// The loading screen, from the first frame until [_open] is done.
class _Start extends StatelessWidget {
  const _Start(this.opening);

  final Future<BdStarterApp> opening;

  @override
  Widget build(BuildContext context) => FutureBuilder(
        future: opening,
        builder: (context, opened) => BdLogos(
          client: _client,
          cache: _logos,
          child: Directionality(
            textDirection: TextDirection.ltr,
            child: BdLoadingScreen(
              loading: !opened.hasData,
              placeholder: Image.asset('assets/launch-logo.png'),
              child: opened.data ?? const SizedBox.shrink(),
            ),
          ),
        ),
      );
}

/// A stable per-install id for the cart, kept on the device so a cart
/// survives a relaunch. It is an opaque id, not a secret.
String _visitorToken(SharedPreferences? prefs) {
  const key = 'bd.visitor';
  final kept = prefs?.getString(key);
  if (kept != null && kept.isNotEmpty) return kept;
  final random = Random.secure();
  final token = List.generate(
      16, (_) => random.nextInt(256).toRadixString(16).padLeft(2, '0')).join();
  prefs?.setString(key, token);
  return token;
}

class BdStarterApp extends StatelessWidget {
  const BdStarterApp(
      {super.key,
      required this.visitorToken,
      required this.state,
      this.client});

  final String visitorToken;
  final AppState state;

  /// Null when unconfigured.
  final BdClient? client;

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      title: 'BD Flutter starter',
      theme: ThemeData(colorSchemeSeed: Colors.indigo, useMaterial3: true),
      darkTheme: ThemeData(
          colorSchemeSeed: Colors.indigo,
          brightness: Brightness.dark,
          useMaterial3: true),
      // Above the navigator, so pushed screens (a product, a post) see them
      // too.
      builder: (context, child) => AppScope(
        state: state,
        child:
            BdScope(client: client, visitorToken: visitorToken, child: child!),
      ),
      home: const _Home(),
    );
  }
}

class _Home extends StatefulWidget {
  const _Home();

  @override
  State<_Home> createState() => _HomeState();
}

class _HomeState extends State<_Home> {
  bool _countedCart = false;

  late final AppLifecycleListener _lifecycle;

  @override
  void initState() {
    super.initState();
    // Back from the browser, or after a while away: the customer may have a
    // plan now.
    _lifecycle = AppLifecycleListener(
        onResume: () => AppScope.read(context).paywall.recheck());
  }

  @override
  void dispose() {
    _lifecycle.dispose();
    super.dispose();
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (_countedCart) return;
    _countedCart = true;
    // The Cart tab's badge, from the cart this device already has.
    final scope = BdScope.of(context);
    final app = AppScope.read(context);
    scope.client
        ?.cart(scope.visitorToken)
        .then(app.noteCart, onError: (Object _) {});
  }

  static Widget _page(AppTab tab) => switch (tab) {
        AppTab.shop => const StorefrontPage(),
        AppTab.cart => const CartPage(),
        AppTab.blog => const BlogTab(),
        AppTab.chat => const ChatPage(),
        AppTab.form => const FormPage(
            host: _host, publishableKey: _publishableKey, form: _form),
        AppTab.quiz => const QuizPage(
            host: _host, publishableKey: _publishableKey, quiz: _quiz),
        AppTab.account =>
          const AccountPage(host: _host, publishableKey: _publishableKey),
      };

  @override
  Widget build(BuildContext context) {
    final configured = BdScope.of(context).isConfigured;
    final app = AppScope.of(context);
    final inCart = app.cartCount;
    // Seven tabs: the chosen one's name shows when it fits on one line.
    final named = MediaQuery.sizeOf(context).width / AppTab.values.length >
        MediaQuery.textScalerOf(context).clamp(maxScaleFactor: 1.3).scale(52);

    return Scaffold(
      body: Column(
        children: [
          if (!configured)
            // The banner takes the status bar's space, so the page below
            // doesn't pad for it again.
            Container(
              width: double.infinity,
              color: Colors.amber.withValues(alpha: 0.25),
              child: const SafeArea(
                bottom: false,
                child: Padding(
                  padding: EdgeInsets.all(8),
                  child: Text(
                    'Not connected to BD — pass --dart-define=BD_SITE_ID and BD_PK.',
                    style: TextStyle(fontSize: 12),
                  ),
                ),
              ),
            ),
          Expanded(
            // The Builder's context, not this one: the Scaffold has already
            // made room for the keyboard, and the page would make it again.
            child: Builder(
              builder: (context) => MediaQuery.removePadding(
                  context: context,
                  removeTop: !configured,
                  child: _page(app.tab)),
            ),
          ),
        ],
      ),
      bottomNavigationBar: NavigationBar(
        selectedIndex: app.tab.index,
        labelBehavior: named
            ? NavigationDestinationLabelBehavior.onlyShowSelected
            : NavigationDestinationLabelBehavior.alwaysHide,
        onDestinationSelected: (index) => app.tab = AppTab.values[index],
        destinations: [
          const NavigationDestination(
              icon: Icon(Icons.storefront), label: 'Shop'),
          NavigationDestination(
            icon: MediaQuery.withClampedTextScaling(
              maxScaleFactor: 1.3,
              child: Badge.count(
                  count: inCart,
                  isLabelVisible: inCart > 0,
                  child: const Icon(Icons.shopping_cart)),
            ),
            label: 'Cart',
          ),
          const NavigationDestination(icon: Icon(Icons.article), label: 'Blog'),
          const NavigationDestination(
              icon: Icon(Icons.chat_bubble), label: 'Chat'),
          const NavigationDestination(
              icon: Icon(Icons.assignment), label: 'Form'),
          const NavigationDestination(icon: Icon(Icons.quiz), label: 'Quiz'),
          const NavigationDestination(
              icon: Icon(Icons.person), label: 'Account'),
        ],
      ),
    );
  }
}

import 'package:businessdash_forms/businessdash_forms.dart';
import 'package:businessdash_sdk/businessdash_sdk.dart';
// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_web_auth_2/flutter_web_auth_2.dart';

import 'account_parts.dart';
import 'app_state.dart';
import 'bd_scope.dart';
import 'layout.dart';
import 'members_page.dart';
import 'plans_page.dart';
import 'todos_page.dart';

/// The app's URL scheme. "Continue with Google / Apple / GitHub / Discord"
/// comes back to `bdstarter://bd-oauth`; on Android, flutter_web_auth_2's
/// `CallbackActivity` has to be registered for it in AndroidManifest.xml
/// (see the README). iOS needs nothing.
const bdCallbackScheme = 'bdstarter';

/// Which "Continue with …" buttons to show:
/// `--dart-define=BD_OAUTH_PROVIDERS=google,apple,discord`. Unset or empty:
/// email and password only.
const _oauthProviders = String.fromEnvironment('BD_OAUTH_PROVIDERS');

/// The customer's account. Signed out, it's the business's own sign-in
/// screen (`BdSignIn` from businessdash_forms): its name, logo and brand
/// colours from BD; password, emailed codes, and the provider links the
/// business has switched on — WorkOS underneath, through BD's
/// `auth/customer/*` routes, with the publishable key.
class AccountPage extends StatefulWidget {
  const AccountPage(
      {super.key, required this.host, required this.publishableKey});

  final String host;
  final String publishableKey;

  @override
  State<AccountPage> createState() => _AccountPageState();
}

class _AccountPageState extends State<AccountPage> {
  late final BdSignInBackend? _backend = widget.publishableKey.isEmpty
      ? null
      : BdBusinessDashSignInBackend(
          publishableKey: widget.publishableKey, host: Uri.parse(widget.host));

  // Account calls belong to the business the key is for, not to a site, so
  // this client needs no site id.
  late final BdClient? _client = widget.publishableKey.isEmpty
      ? null
      : BdClient(
          host: Uri.parse(widget.host),
          publishableKey: widget.publishableKey,
          siteId: '');
  bool _deleting = false;

  static const _deleteFailed =
      "Your account couldn't be deleted just now. Please try again in a minute.";

  /// Asks, then deletes the customer's account with this business and signs
  /// them out here.
  Future<void> _confirmDelete(BdSignInSession session) async {
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Delete your account?'),
        content: const Text(
          "Your profile, saved settings and cart are deleted and you're signed out. This can't be undone.",
        ),
        actions: [
          TextButton(
              onPressed: () => Navigator.pop(context, false),
              child: const Text('Cancel')),
          TextButton(
            onPressed: () => Navigator.pop(context, true),
            style: TextButton.styleFrom(
                foregroundColor: Theme.of(context).colorScheme.error),
            child: const Text('Delete account'),
          ),
        ],
      ),
    );
    final client = _client;
    final token = session.sessionToken;
    if (confirmed != true || !mounted || client == null || token == null) {
      return;
    }

    setState(() => _deleting = true);
    String? problem;
    var signedOut = false;
    try {
      await client.deleteAccount(token);
      signedOut = true;
    } on BdHttpException catch (error) {
      signedOut = error.status == 401;
      problem = signedOut
          ? 'Your sign-in has expired. Sign in again, then delete your account.'
          : _deleteFailed;
    } on Exception {
      problem = _deleteFailed;
    }
    if (!mounted) return;
    setState(() => _deleting = false);
    if (signedOut) AppScope.read(context).session = null;
    if (problem != null) {
      ScaffoldMessenger.of(context)
          .showSnackBar(SnackBar(content: Text(problem)));
    }
  }

  /// The browser's own sign-in (ASWebAuthenticationSession / a Custom Tab),
  /// back on [scheme] with the result.
  Future<Uri> _authenticate(Uri url, String scheme) async {
    try {
      return Uri.parse(await FlutterWebAuth2.authenticate(
          url: url.toString(), callbackUrlScheme: scheme));
    } on PlatformException catch (error) {
      if (error.code == 'CANCELED') throw const BdSignInCancelled();
      rethrow;
    }
  }

  void _open(WidgetBuilder page) =>
      Navigator.of(context).push(MaterialPageRoute<void>(builder: page));

  Future<void> _signOut() async {
    final app = AppScope.read(context);
    // [bd:devicestore]
    // Todos added offline and not sent yet: signing out would drop them.
    final owner = app.userId;
    final unsent =
        owner == null ? 0 : await app.deviceStore?.unsentCount(owner) ?? 0;
    if (unsent > 0) {
      if (!mounted) return;
      final discard = await showDialog<bool>(
        context: context,
        builder: (context) => AlertDialog(
          title: const Text("Some of your changes haven't been sent yet"),
          content: const Text(
              "They're saved on this device until you're back online. Signing out removes them."),
          actions: [
            TextButton(
                onPressed: () => Navigator.pop(context, false),
                child: const Text('Cancel')),
            TextButton(
                onPressed: () => Navigator.pop(context, true),
                child: const Text('Sign out and discard them')),
          ],
        ),
      );
      if (discard != true) return;
    }
    // [/bd:devicestore]
    app.session = null;
  }

  @override
  Widget build(BuildContext context) {
    final backend = _backend;
    // The session lives in AppState: the blog and reviews send it too, and
    // it outlasts this tab. A real app keeps `session.sessionToken` in the
    // Keychain / Keystore (flutter_secure_storage) so a sign-in survives a
    // relaunch, and sends it as `X-BD-Session-Token` on customer-portal calls.
    final app = AppScope.of(context);
    final session = app.session;
    return Scaffold(
      appBar: AppBar(
        title: const Text('Account'),
        actions: [
          TextButton(
            onPressed: () => _open((_) => const PlansPage()),
            child: const Text('Plans'),
          ),
          TextButton(
            onPressed: () => _open((_) => const MembersPage()),
            child: const Text('Members'),
          ),
        ],
      ),
      body: switch ((backend, session)) {
        (null, _) => const Center(
            child: Padding(
              padding: EdgeInsets.all(24),
              child: Text('Pass --dart-define=BD_PK to sign in.',
                  textAlign: TextAlign.center),
            ),
          ),
        (final backend?, null) => BdSignIn(
            backend: backend,
            tagline: 'Sign in to see your jobs, quotes and invoices.',
            authenticate: _authenticate,
            callbackScheme: bdCallbackScheme,
            oauthProviders: BdOAuthProvider.parse(_oauthProviders),
            onSignedIn: (signedIn) {
              final wanted = app.takeAfterSignIn();
              app.session = signedIn;
              if (wanted != null) _open(wanted);
            },
          ),
        (_, final session?) => ListView(
            padding: pageInsets(context, const EdgeInsets.all(24)),
            children: [
              Text('My account',
                  style: Theme.of(context).textTheme.headlineMedium),
              const SizedBox(height: 4),
              Text(AccountText.greeting(session.user.firstName)),
              Text('Signed in as ${session.user.email ?? 'a customer'}.',
                  style: Theme.of(context).textTheme.bodySmall),
              const SizedBox(height: 12),
              Align(
                alignment: Alignment.centerLeft,
                child: FilledButton.tonal(
                  onPressed: _signOut,
                  child: const Text('Sign out'),
                ),
              ),
              const SizedBox(height: 24),
              if (BdScope.of(context).client ?? _client case final client?)
                AccountDashboard(client: client),
              const SizedBox(height: 24),
              // Your custom database: the todos this customer added.
              OutlinedButton(
                onPressed: () => Navigator.of(context).push(
                    MaterialPageRoute<void>(builder: (_) => const TodosPage())),
                child: const Text('My todos'),
              ),
              // Google Play and the App Store require it in the app, not on a website.
              TextButton(
                onPressed: _deleting ? null : () => _confirmDelete(session),
                style: TextButton.styleFrom(
                    foregroundColor: Theme.of(context).colorScheme.error),
                child: const Text('Delete my account'),
              ),
              Text(
                'Deletes your account with us. Records of past orders and invoices stay with us, as the law asks.',
                textAlign: TextAlign.center,
                style: Theme.of(context).textTheme.bodySmall,
              ),
            ],
          ),
      },
    );
  }
}

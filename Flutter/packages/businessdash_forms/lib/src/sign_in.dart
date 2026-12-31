import 'dart:async';

// ignore: deprecated_member_use
import 'package:flutter/cupertino.dart';
// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:flutter/foundation.dart' show defaultTargetPlatform;
import 'package:flutter/services.dart';

import 'provider_buttons.dart';
import 'sign_in_core.dart';
import 'style.dart' show BdControlStyle;

/// The business's own sign-in screen — the same screen as `<BdSignIn>` on the
/// web, the Swift `BdSignInView` and the Kotlin `BdSignIn`, drawn the way
/// [BdForm] draws its fields (Material on Android, Cupertino on iOS):
///
/// - its name, logo and brand colours from BD (Settings → Branding): the
///   primary on the main button, the secondary on links;
/// - each box checked when the person leaves it, and every box when they
///   press the button — the same rules BD runs again;
/// - password sign-in, create account and reset with an emailed code, and
///   "Continue with Google / Apple / GitHub / Discord" — whichever the
///   business offers — all through WorkOS, behind BD's `auth/customer/*`.
///
/// ```dart
/// BdSignIn(
///   backend: BdBusinessDashSignInBackend(publishableKey: 'pk_live_…'),
///   authenticate: (url, scheme) => FlutterWebAuth2.authenticate(
///     url: url.toString(), callbackUrlScheme: scheme).then(Uri.parse),
///   callbackScheme: 'bdstarter',
///   onSignedIn: (session) => save(session.sessionToken),
/// )
/// ```
class BdSignIn extends StatefulWidget {
  const BdSignIn({
    super.key,
    required this.backend,
    required this.onSignedIn,
    this.start = BdSignInStart.signIn,
    this.businessName,
    this.tagline,
    this.logo,
    this.strings = const BdSignInStrings(),
    this.authenticate,
    this.callbackScheme,
    this.oauthProviders,
    this.controls = BdControlStyle.adaptive,
    this.padding = const EdgeInsets.fromLTRB(24, 32, 24, 24),
  });

  final BdSignInBackend backend;

  /// Called once someone is signed in. Keep [BdSignInSession.sessionToken]
  /// in secure storage.
  final FutureOr<void> Function(BdSignInSession session) onSignedIn;
  final BdSignInStart start;

  /// The business's name. Null: the name BD has for the business.
  final String? businessName;

  /// A line under the sign-in title.
  final String? tagline;

  /// The app's own logo. Null: the logo from BD's branding settings.
  final Widget? logo;
  final BdSignInStrings strings;

  /// Opens a provider's page in a browser auth session. Null: no
  /// "Continue with …" buttons.
  final BdWebAuthenticate? authenticate;

  /// The app's URL scheme; provider sign-ins come back to `{scheme}://bd-oauth`.
  final String? callbackScheme;

  /// Which of the providers BD offers to show ([BdOAuthProvider.parse] reads
  /// a setting). Null: all of them; empty: none.
  final List<BdOAuthProvider>? oauthProviders;
  final BdControlStyle controls;
  final EdgeInsets padding;

  @override
  State<BdSignIn> createState() => _BdSignInState();
}

class _BdSignInState extends State<BdSignIn> {
  late BdSignInController _c;
  final Map<BdSignInBox, FocusNode> _focus = {};
  final Map<BdSignInBox, TextEditingController> _text = {};
  int _focusHandled = 0;

  @override
  void initState() {
    super.initState();
    for (final box in BdSignInBox.values) {
      final node = FocusNode();
      node.addListener(() {
        if (!node.hasFocus) _c.blur(box);
      });
      _focus[box] = node;
      _text[box] = TextEditingController();
    }
    _c = _make();
  }

  BdSignInController _make() {
    final controller = BdSignInController(
      backend: widget.backend,
      onSignedIn: (session) => widget.onSignedIn(session),
      start: widget.start,
      businessName: widget.businessName,
      tagline: widget.tagline,
      strings: widget.strings,
      authenticate: widget.authenticate,
      callbackScheme: widget.callbackScheme,
      oauthProviders: widget.oauthProviders,
    )..addListener(_changed);
    unawaited(controller.load());
    return controller;
  }

  @override
  void didUpdateWidget(BdSignIn old) {
    super.didUpdateWidget(old);
    if (old.backend != widget.backend || old.start != widget.start) {
      _c
        ..removeListener(_changed)
        ..dispose();
      _c = _make();
    }
  }

  void _changed() {
    // What the controller holds wins: it filters the code box and clears
    // boxes on a step change.
    for (final box in BdSignInBox.values) {
      final value = _c.value(box);
      final text = _text[box]!;
      if (text.text != value) {
        text.value = TextEditingValue(
            text: value,
            selection: TextSelection.collapsed(offset: value.length));
      }
    }
    if (_c.focusTick != _focusHandled) {
      _focusHandled = _c.focusTick;
      final box = _c.focus;
      if (box != null) {
        WidgetsBinding.instance.addPostFrameCallback((_) {
          if (mounted) _focus[box]?.requestFocus();
        });
      }
    }
    if (mounted) setState(() {});
  }

  @override
  void dispose() {
    _c
      ..removeListener(_changed)
      ..dispose();
    for (final node in _focus.values) {
      node.dispose();
    }
    for (final text in _text.values) {
      text.dispose();
    }
    super.dispose();
  }

  bool get _cupertino => switch (widget.controls) {
        BdControlStyle.material => false,
        BdControlStyle.cupertino => true,
        BdControlStyle.adaptive =>
          defaultTargetPlatform == TargetPlatform.iOS ||
              defaultTargetPlatform == TargetPlatform.macOS,
      };

  @override
  Widget build(BuildContext context) {
    final base = Theme.of(context);
    final dark = base.brightness == Brightness.dark;
    final palette = BdSignInPalette.from(
        _c.options.primaryColor, _c.options.secondaryColor);
    final scheme = palette == null
        ? base.colorScheme
        : base.colorScheme
            .copyWith(primary: palette.accent, onPrimary: palette.onAccent);
    final theme = base.copyWith(
      colorScheme: scheme,
      cupertinoOverrideTheme: CupertinoThemeData(
          primaryColor: scheme.primary, brightness: base.brightness),
    );
    final link = palette?.link(dark: dark) ?? scheme.primary;
    final cupertino = _cupertino;
    final strings = widget.strings;
    final busy = _c.busy;
    final boxes = _c.boxes;
    final names = boxes
        .where((b) => b == BdSignInBox.firstName || b == BdSignInBox.lastName)
        .toList();
    final rest = boxes.where((b) => !names.contains(b)).toList();
    final order = [...names, ...rest];
    final providers = _c.providers;
    final logoUrl = _c.options.logoUrl;
    final muted = cupertino
        ? CupertinoColors.secondaryLabel.resolveFrom(context)
        : scheme.onSurfaceVariant;
    final errorColor = cupertino
        ? CupertinoColors.systemRed.resolveFrom(context)
        : scheme.error;

    Widget field(BdSignInBox box) => _Field(
          box: box,
          label: strings.label(box),
          controller: _text[box]!,
          focusNode: _focus[box]!,
          error: _c.error(box),
          hint: (box == BdSignInBox.password || box == BdSignInBox.newPassword)
              ? _c.hint
              : null,
          creating: _c.step is BdSignInStepCreate,
          cupertino: cupertino,
          enabled: !busy,
          last: order.last == box,
          errorColor: errorColor,
          muted: muted,
          onChanged: (text) => _c.setValue(box, text),
          onSubmitted: () {
            final i = order.indexOf(box);
            if (i + 1 < order.length) {
              _focus[order[i + 1]]?.requestFocus();
            } else {
              unawaited(_c.submit());
            }
          },
        );

    return Theme(
      data: theme,
      child: AutofillGroup(
        child: SingleChildScrollView(
          padding: widget.padding,
          keyboardDismissBehavior: ScrollViewKeyboardDismissBehavior.onDrag,
          child: Center(
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 480),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                spacing: 16,
                children: [
                  if (widget.logo != null)
                    Align(
                        alignment: AlignmentDirectional.centerStart,
                        child: widget.logo)
                  else if (logoUrl != null)
                    Align(
                      alignment: AlignmentDirectional.centerStart,
                      child: Image.network(
                        logoUrl,
                        height: 48,
                        fit: BoxFit.contain,
                        semanticLabel: _c.options.name,
                        errorBuilder: (_, _, _) => const SizedBox.shrink(),
                      ),
                    ),
                  Semantics(
                    header: true,
                    child: Text(_c.title,
                        style: theme.textTheme.headlineSmall
                            ?.copyWith(fontWeight: FontWeight.w700)),
                  ),
                  if (_c.subtitle != null)
                    Text(_c.subtitle!,
                        style:
                            theme.textTheme.bodyMedium?.copyWith(color: muted)),
                  if (providers.isNotEmpty)
                    Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      spacing: 12,
                      children: [
                        for (final p in providers)
                          BdProviderButton(
                            provider: p,
                            title: strings.continueWith(p),
                            onPressed: busy
                                ? null
                                : () => unawaited(_c.continueWith(p)),
                            cupertino: cupertino,
                            // The screen's own radius: the main button's.
                            radius: cupertino ? 12 : 24,
                          ),
                      ],
                    ),
                  if (providers.isNotEmpty && boxes.isNotEmpty)
                    Row(
                      spacing: 12,
                      children: [
                        Expanded(child: Divider(color: theme.dividerColor)),
                        Text(strings.or,
                            style: theme.textTheme.bodySmall
                                ?.copyWith(color: muted)),
                        Expanded(child: Divider(color: theme.dividerColor)),
                      ],
                    ),
                  if (names.isNotEmpty)
                    Row(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      spacing: 12,
                      children: [
                        for (final b in names) Expanded(child: field(b))
                      ],
                    ),
                  for (final b in rest) field(b),
                  if (_c.problem != null)
                    Semantics(
                      liveRegion: true,
                      child: Text(_c.problem!,
                          style: theme.textTheme.bodyMedium
                              ?.copyWith(color: errorColor)),
                    ),
                  if (_c.notice != null)
                    Semantics(
                      liveRegion: true,
                      child: Text(_c.notice!,
                          style: theme.textTheme.bodyMedium
                              ?.copyWith(color: muted)),
                    ),
                  _PrimaryButton(
                    label: _c.primaryLabel,
                    busy: busy,
                    cupertino: cupertino,
                    color: scheme.primary,
                    onColor: scheme.onPrimary,
                    onPressed: () => unawaited(_c.submit()),
                  ),
                  Column(
                    spacing: 4,
                    children: [
                      for (final (id, label) in _c.links)
                        TextButton(
                          onPressed: busy && id != BdSignInLink.backToSignIn
                              ? null
                              : () => _c.follow(id),
                          style: TextButton.styleFrom(foregroundColor: link),
                          child: Text(label, textAlign: TextAlign.center),
                        ),
                    ],
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }
}

class _Field extends StatelessWidget {
  const _Field({
    required this.box,
    required this.label,
    required this.controller,
    required this.focusNode,
    required this.error,
    required this.hint,
    required this.creating,
    required this.cupertino,
    required this.enabled,
    required this.last,
    required this.errorColor,
    required this.muted,
    required this.onChanged,
    required this.onSubmitted,
  });

  final BdSignInBox box;
  final String label;
  final TextEditingController controller;
  final FocusNode focusNode;
  final String? error;
  final String? hint;
  final bool creating;
  final bool cupertino;
  final bool enabled;
  final bool last;
  final Color errorColor;
  final Color muted;
  final ValueChanged<String> onChanged;
  final VoidCallback onSubmitted;

  bool get _secret =>
      box == BdSignInBox.password || box == BdSignInBox.newPassword;

  TextInputType get _keyboard => switch (box) {
        BdSignInBox.email => TextInputType.emailAddress,
        BdSignInBox.code => TextInputType.number,
        BdSignInBox.firstName || BdSignInBox.lastName => TextInputType.name,
        _ => TextInputType.visiblePassword,
      };

  List<String> get _autofill => switch (box) {
        BdSignInBox.firstName => const [AutofillHints.givenName],
        BdSignInBox.lastName => const [AutofillHints.familyName],
        BdSignInBox.email => const [AutofillHints.email],
        BdSignInBox.password => [
            if (creating) AutofillHints.newPassword else AutofillHints.password
          ],
        BdSignInBox.newPassword => const [AutofillHints.newPassword],
        BdSignInBox.code => const [AutofillHints.oneTimeCode],
      };

  List<TextInputFormatter> get _formatters => box == BdSignInBox.code
      ? [
          FilteringTextInputFormatter.digitsOnly,
          LengthLimitingTextInputFormatter(6)
        ]
      : const [];

  TextCapitalization get _capitalization =>
      box == BdSignInBox.firstName || box == BdSignInBox.lastName
          ? TextCapitalization.words
          : TextCapitalization.none;

  @override
  Widget build(BuildContext context) {
    final action = last ? TextInputAction.go : TextInputAction.next;
    if (cupertino) {
      return Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        spacing: 4,
        children: [
          Text(label, style: TextStyle(fontSize: 13, color: muted)),
          CupertinoTextField(
            controller: controller,
            focusNode: focusNode,
            enabled: enabled,
            padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 12),
            decoration: BoxDecoration(
              color: CupertinoColors.tertiarySystemFill.resolveFrom(context),
              borderRadius: BorderRadius.circular(10),
              border: error != null
                  ? Border.all(color: errorColor, width: 1.5)
                  : null,
            ),
            obscureText: _secret,
            keyboardType: _keyboard,
            textCapitalization: _capitalization,
            autocorrect: false,
            enableSuggestions: false,
            autofillHints: _autofill,
            inputFormatters: _formatters,
            textInputAction: action,
            onChanged: onChanged,
            onSubmitted: (_) => onSubmitted(),
          ),
          if (error != null)
            Text(error!, style: TextStyle(fontSize: 13, color: errorColor))
          else if (hint != null)
            Text(hint!, style: TextStyle(fontSize: 13, color: muted)),
        ],
      );
    }
    OutlineInputBorder border(Color color, [double width = 1]) =>
        OutlineInputBorder(
          borderRadius: BorderRadius.circular(4),
          borderSide: BorderSide(color: color, width: width),
        );
    final scheme = Theme.of(context).colorScheme;
    return TextField(
      controller: controller,
      focusNode: focusNode,
      enabled: enabled,
      decoration: InputDecoration(
        labelText: label,
        errorText: error,
        helperText: error == null ? hint : null,
        border: border(scheme.outline),
        enabledBorder: border(scheme.outline),
        focusedBorder: border(scheme.primary, 2),
        errorBorder: border(errorColor),
        focusedErrorBorder: border(errorColor, 2),
      ),
      obscureText: _secret,
      keyboardType: _keyboard,
      textCapitalization: _capitalization,
      autocorrect: false,
      enableSuggestions: false,
      autofillHints: _autofill,
      inputFormatters: _formatters,
      textInputAction: action,
      onChanged: onChanged,
      onSubmitted: (_) => onSubmitted(),
      onTapOutside: (_) => focusNode.unfocus(),
    );
  }
}

class _PrimaryButton extends StatelessWidget {
  const _PrimaryButton({
    required this.label,
    required this.busy,
    required this.cupertino,
    required this.color,
    required this.onColor,
    required this.onPressed,
  });

  final String label;
  final bool busy;
  final bool cupertino;
  final Color color;
  final Color onColor;
  final VoidCallback onPressed;

  @override
  Widget build(BuildContext context) {
    final child = busy
        ? SizedBox.square(
            dimension: 20,
            child: cupertino
                ? CupertinoActivityIndicator(color: onColor)
                : CircularProgressIndicator(strokeWidth: 2, color: onColor),
          )
        : Text(label);
    return Semantics(
      button: true,
      label: label,
      excludeSemantics: busy,
      child: FilledButton(
        onPressed: busy ? null : onPressed,
        style: FilledButton.styleFrom(
          backgroundColor: color,
          foregroundColor: onColor,
          disabledBackgroundColor: color.withValues(alpha: 0.6),
          disabledForegroundColor: onColor,
          minimumSize: Size.fromHeight(cupertino ? 50 : 48),
          shape: RoundedRectangleBorder(
              borderRadius: BorderRadius.circular(cupertino ? 12 : 24)),
          textStyle: const TextStyle(fontSize: 16, fontWeight: FontWeight.w600),
        ),
        child: child,
      ),
    );
  }
}

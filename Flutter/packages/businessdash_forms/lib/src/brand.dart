import 'dart:async';

import 'package:businessdash_sdk/businessdash_sdk.dart';
// ignore: deprecated_member_use
import 'package:flutter/material.dart';

/// Hands the app's logo cache to every [BdLogo] below it.
///
/// ```dart
/// BdLogos(client: client, cache: BdLogoCache(store: myStore), child: app)
/// ```
///
/// Checks for newer logos at launch and each time the app comes to the front,
/// five minutes apart at most.
class BdLogos extends StatefulWidget {
  const BdLogos(
      {super.key,
      required this.client,
      required this.cache,
      required this.child});

  /// Null for an app with no keys yet: every logo shows its placeholder.
  final BdClient? client;

  /// Keep one for the life of the app.
  final BdLogoCache cache;
  final Widget child;

  @override
  State<BdLogos> createState() => _BdLogosState();
}

class _BdLogosState extends State<BdLogos> {
  late final AppLifecycleListener _lifecycle;
  StreamSubscription<void>? _changes;
  int _version = 0;

  @override
  void initState() {
    super.initState();
    _lifecycle = AppLifecycleListener(onResume: _refresh);
    _listen();
  }

  @override
  void didUpdateWidget(BdLogos old) {
    super.didUpdateWidget(old);
    if (old.cache != widget.cache) _listen();
    if (old.client?.siteId != widget.client?.siteId) _refresh();
  }

  void _listen() {
    unawaited(_changes?.cancel());
    _changes = widget.cache.changes.listen((_) => setState(() => _version++));
    _refresh();
  }

  void _refresh() {
    if (widget.client case final client?) {
      unawaited(widget.cache.refresh(client));
    }
  }

  @override
  void dispose() {
    _lifecycle.dispose();
    unawaited(_changes?.cancel());
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => _LogoScope(
      siteId: widget.client?.siteId,
      cache: widget.cache,
      version: _version,
      child: widget.child);
}

class _LogoScope extends InheritedWidget {
  const _LogoScope(
      {required this.siteId,
      required this.cache,
      required this.version,
      required super.child});

  final String? siteId;
  final BdLogoCache cache;
  final int version;

  @override
  bool updateShouldNotify(_LogoScope old) =>
      siteId != old.siteId || cache != old.cache || version != old.version;
}

/// The business's logo, kept on the device and up to date with the dashboard.
///
/// ```dart
/// BdLogo(BdLogoKind.app, height: 32)
/// BdLogo(BdLogoKind.company, height: 40, placeholder: Image.asset('logo.png'))
/// ```
///
/// It shows the last logo it saw, and a newer one replaces it everywhere it's
/// on screen, with no app update. (The launcher icon is part of the app and
/// can't change this way: it takes a new version.) Needs a [BdLogos] above it.
class BdLogo extends StatelessWidget {
  const BdLogo(this.kind,
      {super.key,
      this.width,
      this.height,
      this.fit = BoxFit.contain,
      this.placeholder});

  final BdLogoKind kind;
  final double? width;
  final double? height;
  final BoxFit fit;

  /// Your own, until there's one to show. Nothing by default.
  final Widget? placeholder;

  @override
  Widget build(BuildContext context) {
    final scope = context.dependOnInheritedWidgetOfExactType<_LogoScope>();
    final siteId = scope?.siteId;
    final instead = placeholder ?? const SizedBox.shrink();
    if (scope == null || siteId == null) return instead;
    final bytes = scope.cache.bytes(kind, siteId);
    if (bytes == null) return instead;
    return Image.memory(
      bytes,
      width: width,
      height: height,
      fit: fit,
      gaplessPlayback: true,
      semanticLabel: scope.cache.branding(siteId)?.name ?? 'Logo',
      // An SVG, which Flutter doesn't draw.
      errorBuilder: (_, _, _) => instead,
    );
  }
}

/// [child] under a loading screen until it's ready: the business's own logo,
/// with a spinner if it takes more than a moment.
///
/// It follows the launch screen in the same place and color, so one runs into
/// the other. It lifts after [limit] whatever happens, so a slow connection
/// never keeps someone out of an app that works without one.
class BdLoadingScreen extends StatefulWidget {
  const BdLoadingScreen({
    super.key,
    required this.loading,
    required this.child,
    this.background,
    this.placeholder,
    this.limit = const Duration(seconds: 4),
  });

  final bool loading;
  final Widget child;

  /// The launch screen's color. White, or black in dark mode, by default.
  final Color? background;

  /// The launch screen's picture, until the business's logo has been seen.
  final Widget? placeholder;
  final Duration limit;

  @override
  State<BdLoadingScreen> createState() => _BdLoadingScreenState();
}

class _BdLoadingScreenState extends State<BdLoadingScreen> {
  late final Timer _limit;
  late final Timer _slowly;
  bool _lifted = false;
  bool _slow = false;
  bool _gone = false;

  @override
  void initState() {
    super.initState();
    _lifted = _gone = !widget.loading;
    _limit = Timer(widget.limit, () => setState(() => _lifted = true));
    // A spinner that flashes by is worse than none.
    _slowly = Timer(
        const Duration(milliseconds: 600), () => setState(() => _slow = true));
  }

  @override
  void didUpdateWidget(BdLoadingScreen old) {
    super.didUpdateWidget(old);
    if (!widget.loading) _lifted = true;
  }

  @override
  void dispose() {
    _limit.cancel();
    _slowly.cancel();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final dark = MediaQuery.platformBrightnessOf(context) == Brightness.dark;
    return Stack(
      // `child` keeps its place, so lifting the screen doesn't restart it.
      fit: StackFit.expand,
      children: [
        ExcludeSemantics(excluding: !_lifted, child: widget.child),
        if (!_gone)
          AnimatedOpacity(
            opacity: _lifted ? 0 : 1,
            duration: const Duration(milliseconds: 250),
            onEnd: () => setState(() => _gone = _lifted),
            child: AbsorbPointer(
              absorbing: !_lifted,
              child: Semantics(
                label: 'Loading',
                child: ExcludeSemantics(
                  child: ColoredBox(
                    color: widget.background ??
                        (dark ? Colors.black : Colors.white),
                    child: Stack(
                      alignment: Alignment.center,
                      children: [
                        ClipRRect(
                          borderRadius: BorderRadius.circular(26),
                          child: SizedBox.square(
                            dimension: 120,
                            child: BdLogo(BdLogoKind.app,
                                placeholder: widget.placeholder),
                          ),
                        ),
                        Transform.translate(
                          offset: const Offset(0, 100),
                          child: AnimatedOpacity(
                            opacity: _slow ? 1 : 0,
                            duration: const Duration(milliseconds: 250),
                            child: const SizedBox.square(
                                dimension: 28,
                                child:
                                    CircularProgressIndicator(strokeWidth: 3)),
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ),
      ],
    );
  }
}

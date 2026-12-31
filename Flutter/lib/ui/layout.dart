import 'dart:math';

// ignore: deprecated_member_use
import 'package:flutter/material.dart';

/// The space around a page's list: [base], plus the notch and the home bar,
/// plus wide margins on a tablet so nothing is wider than [maxWidth].
EdgeInsets pageInsets(BuildContext context, EdgeInsets base,
    {double maxWidth = 720}) {
  final safe = MediaQuery.paddingOf(context);
  final spare = (MediaQuery.sizeOf(context).width - maxWidth) / 2;
  return base +
      EdgeInsets.only(
        left: max(safe.left, spare),
        right: max(safe.right, spare),
        bottom: safe.bottom,
      );
}

/// Green for "it worked", light enough to read in dark mode.
Color okColor(BuildContext context) =>
    Theme.of(context).brightness == Brightness.dark
        ? Colors.green.shade300
        : Colors.green.shade700;

/// A page that scrolls by itself (a form, a quiz): clear of the notch, and no
/// wider than [maxWidth].
class PageWidth extends StatelessWidget {
  const PageWidth({super.key, required this.child, this.maxWidth = 720});

  final Widget child;
  final double maxWidth;

  @override
  Widget build(BuildContext context) => SafeArea(
        top: false,
        bottom: false,
        child: Align(
          alignment: Alignment.topCenter,
          child: ConstrainedBox(
              constraints: BoxConstraints(maxWidth: maxWidth), child: child),
        ),
      );
}

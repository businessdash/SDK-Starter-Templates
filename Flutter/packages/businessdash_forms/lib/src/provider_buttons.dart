// The "Continue with Apple / Google / Discord" buttons, each drawn to its
// owner's rules for a sign-in button. A brand's button is the brand's, not
// the app's: its colours, logo and wording are never themed.
//
// The rules, the numbers and the artwork come from `sdk/brand-buttons` in the
// BusinessDash repository (README.md there is the one source of truth; the
// files under `assets/brand_buttons` and `fonts` are copies of its artwork).
//
// Apple   — Human Interface Guidelines, "Sign in with Apple". Black with a
//           white logo and title on a light screen, white with black on a
//           dark one. The title is the system font, medium, 43% of the
//           button's height. The logo comes from ONE place: [_AppleLogo].
// Google  — "Sign in with Google" branding guidelines. Light: white fill,
//           #747775 1px inside stroke, #1F1F1F title. Dark: #131314 fill,
//           #8E918F stroke, #E3E3E3 title. Google's own colour "G" image at
//           its own size, never recoloured. Google Sans Medium 14/20.
//           iOS: 16 before the G, 12 between G and title, 16 after.
//           Android: Google's 40dp button scaled 1.2× to 48dp (G 24, title
//           17, spacing 14 / 12 / 14).
// Discord — discord.com/branding. Discord's white symbol, whole and in
//           proportion, on Blurple (#5865F2), beside the word "Discord".
//
// Every provider button on a screen is the same height (44 on iOS, 48 on
// Android) and width. Pressed is 70% opacity and disabled 50%: a brand is
// never recoloured to show state.

// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:flutter/foundation.dart'
    show LicenseEntryWithLineBreaks, LicenseRegistry, defaultTargetPlatform;
import 'package:flutter/services.dart' show rootBundle;

import 'icons.dart' show BdSvg;
import 'sign_in_core.dart' show BdOAuthProvider;

const String _package = 'businessdash_forms';

/// One "Continue with …" button. Apple, Google and Discord are drawn to
/// their own rules; any other provider gets a neutral outlined button of the
/// same height.
class BdProviderButton extends StatefulWidget {
  const BdProviderButton({
    super.key,
    required this.provider,
    required this.title,
    required this.onPressed,
    required this.cupertino,
    this.radius = 12,
  });

  final BdOAuthProvider provider;

  /// "Continue with Google" and so on, from the screen's strings.
  final String title;

  /// Null: the button is disabled (50% opacity).
  final VoidCallback? onPressed;

  /// iOS proportions (44 tall) rather than Android's (48dp).
  final bool cupertino;

  /// The screen's own corner radius.
  final double radius;

  /// The height every provider button shares.
  static double heightFor({required bool cupertino}) => cupertino ? 44 : 48;

  @override
  State<BdProviderButton> createState() => _BdProviderButtonState();
}

class _BdProviderButtonState extends State<BdProviderButton> {
  bool _pressed = false;
  bool _focused = false;

  @override
  void initState() {
    super.initState();
    _registerGoogleSansLicence();
  }

  void _press(bool down) {
    if (_pressed != down && mounted) setState(() => _pressed = down);
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final dark = theme.brightness == Brightness.dark;
    final height = BdProviderButton.heightFor(cupertino: widget.cupertino);
    final look = switch (widget.provider) {
      BdOAuthProvider.apple => _apple(height, dark),
      BdOAuthProvider.google => _google(dark),
      BdOAuthProvider.discord => _discord(height),
      _ => _neutral(theme),
    };
    final enabled = widget.onPressed != null;
    final shape = BorderRadius.circular(widget.radius);

    return MergeSemantics(
      child: Semantics(
        button: true,
        enabled: enabled,
        child: FocusableActionDetector(
          enabled: enabled,
          mouseCursor:
              enabled ? SystemMouseCursors.click : SystemMouseCursors.basic,
          onShowFocusHighlight: (on) => setState(() => _focused = on),
          actions: {
            ActivateIntent: CallbackAction<ActivateIntent>(
                onInvoke: (_) => widget.onPressed?.call()),
          },
          child: GestureDetector(
            behavior: HitTestBehavior.opaque,
            onTap: widget.onPressed,
            onTapDown: enabled ? (_) => _press(true) : null,
            onTapUp: enabled ? (_) => _press(false) : null,
            onTapCancel: enabled ? () => _press(false) : null,
            child: Opacity(
              opacity: enabled ? (_pressed ? 0.7 : 1) : 0.5,
              child: Container(
                height: height,
                decoration: BoxDecoration(
                  color: look.fill,
                  borderRadius: shape,
                  // Border.all draws inside the box: the stroke never makes
                  // one button bigger than the next.
                  border: look.stroke == null
                      ? null
                      : Border.all(color: look.stroke!, width: 1),
                ),
                // A keyboard's focus ring sits outside the brand's button.
                foregroundDecoration: _focused
                    ? BoxDecoration(
                        borderRadius: shape,
                        border: Border.all(
                          color: theme.colorScheme.primary,
                          width: 2,
                          strokeAlign: BorderSide.strokeAlignOutside,
                        ),
                      )
                    : null,
                padding: look.padding,
                alignment: Alignment.center,
                // The proportions are the brand's, so the phone's text size
                // does not stretch them; a long translation shrinks to fit.
                child: MediaQuery.withNoTextScaling(
                  child: FittedBox(
                    fit: BoxFit.scaleDown,
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        ExcludeSemantics(child: look.logo),
                        SizedBox(width: look.gap),
                        Text(widget.title, maxLines: 1, style: look.title),
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }

  // MARK: Apple

  _Look _apple(double height, bool dark) {
    final fill = dark ? const Color(0xFFFFFFFF) : const Color(0xFF000000);
    final ink = dark ? const Color(0xFF000000) : const Color(0xFFFFFFFF);
    return _Look(
      fill: fill,
      logo: _AppleLogo(buttonHeight: height, color: ink),
      // The logo's own side padding sets the gap to the title.
      gap: 0,
      padding: const EdgeInsets.symmetric(horizontal: 16),
      title: TextStyle(
        inherit: false,
        fontFamily: _systemFont,
        // 43% of the button's height: 19 at 44, 21 at 48.
        fontSize: (height * 0.43).roundToDouble(),
        fontWeight: FontWeight.w500,
        color: ink,
        decoration: TextDecoration.none,
      ),
    );
  }

  // MARK: Google

  _Look _google(bool dark) {
    // Android: Google's 40dp button scaled 1.2× to 48dp, proportions kept.
    final scale = widget.cupertino ? 1.0 : 1.2;
    final edge = widget.cupertino ? 16.0 : 14.0;
    final g = 20 * scale;
    final size = widget.cupertino ? 14.0 : 17.0;
    return _Look(
      fill: dark ? const Color(0xFF131314) : const Color(0xFFFFFFFF),
      stroke: dark ? const Color(0xFF8E918F) : const Color(0xFF747775),
      // Google's own "G", on the fill Google ships it on: white, or #131314
      // in the dark. Never a drawn G.
      logo: Image.asset(
        dark
            ? 'assets/brand_buttons/g_dark.png'
            : 'assets/brand_buttons/g_light.png',
        package: _package,
        width: g,
        height: g,
        filterQuality: FilterQuality.medium,
        excludeFromSemantics: true,
      ),
      gap: 12,
      padding: EdgeInsets.symmetric(horizontal: edge),
      title: TextStyle(
        inherit: false,
        // The package's own font (pubspec.yaml), by its full name so the
        // fallback below is not looked for inside the package too.
        fontFamily: 'packages/$_package/GoogleSans',
        // If the bundled font is missing: the system font at the same weight.
        fontFamilyFallback: [if (_systemFont case final system?) system],
        fontSize: size,
        // 14 / 20 line height.
        height: 20 / 14,
        fontWeight: FontWeight.w500,
        color: dark ? const Color(0xFFE3E3E3) : const Color(0xFF1F1F1F),
        decoration: TextDecoration.none,
      ),
    );
  }

  // MARK: Discord

  _Look _discord(double height) {
    // 18 tall in a 44 button, 20 in a 48 one; the width follows the artwork.
    final tall = height >= 48 ? 20.0 : 18.0;
    return _Look(
      fill: const Color(0xFF5865F2),
      logo: CustomPaint(
        size: Size(
            tall * _discordSymbolSize.width / _discordSymbolSize.height, tall),
        painter: _PathPainter(
          const [(_discordSymbolWhite, Color(0xFFFFFFFF))],
          _discordSymbolSize,
          const Color(0xFFFFFFFF),
        ),
      ),
      gap: 12,
      padding: const EdgeInsets.symmetric(horizontal: 16),
      title: TextStyle(
        inherit: false,
        fontFamily: _systemFont,
        fontSize: 17,
        fontWeight: FontWeight.w600,
        color: const Color(0xFFFFFFFF),
        decoration: TextDecoration.none,
      ),
    );
  }

  // MARK: Everyone else

  _Look _neutral(ThemeData theme) {
    final ink = theme.colorScheme.onSurface;
    return _Look(
      fill: const Color(0x00000000),
      stroke: theme.colorScheme.outline,
      logo: CustomPaint(
        size: const Size.square(18),
        painter: _PathPainter(
          [
            for (final d in _neutralMarks[widget.provider] ?? const <String>[])
              (d, null)
          ],
          const Size.square(24),
          ink,
        ),
      ),
      gap: 10,
      padding: const EdgeInsets.symmetric(horizontal: 16),
      title: (theme.textTheme.labelLarge ?? const TextStyle(fontSize: 14))
          .copyWith(color: ink, fontWeight: FontWeight.w500),
    );
  }
}

/// The platform's own font ("the system font" in Apple's and Discord's
/// rules), whatever font the app's theme uses elsewhere.
String? get _systemFont =>
    Typography.material2021(platform: defaultTargetPlatform)
        .black
        .labelLarge
        ?.fontFamily;

/// What one provider's button looks like.
class _Look {
  const _Look({
    required this.fill,
    required this.logo,
    required this.gap,
    required this.padding,
    required this.title,
    this.stroke,
  });

  final Color fill;
  final Color? stroke;
  final Widget logo;
  final double gap;
  final EdgeInsets padding;
  final TextStyle title;
}

// ─────────────────────────────────────────────────────────────────────────
// THE APPLE LOGO — the ONE place it comes from.
//
// PLACEHOLDER, TO BE REPLACED. Apple allows only its own artwork (Apple
// Design Resources, "logo for a button with text") on this button; a drawn
// or icon-set logo is not allowed. That download needs Apple's licence
// accepted by the account owner, so the files are not in the repository yet.
// Until they are, this widget draws the mark the starter already had.
//
// When `sdk/brand-buttons/apple/apple-logo-white.svg` and
// `apple-logo-black.svg` arrive:
//   1. copy both into `assets/brand_buttons/` (the folder is already in
//      pubspec.yaml);
//   2. make this widget show the white file when [color] is white and the
//      black file when it is black, [buttonHeight] tall, whole: not cropped
//      and with no padding added (the file's own side padding sets the gap
//      to the title, which is why the button's gap is 0);
//   3. delete [_appleLogoPlaceholder].
// Nothing else draws an Apple logo. Do not draw a new one here.
// ─────────────────────────────────────────────────────────────────────────
class _AppleLogo extends StatelessWidget {
  const _AppleLogo({required this.buttonHeight, required this.color});

  /// The button's height: Apple's artwork is as tall as the button.
  final double buttonHeight;

  /// White on the black button, black on the white one.
  final Color color;

  @override
  Widget build(BuildContext context) {
    // The placeholder sits in a square 44% of the button's height, which
    // puts the mark beside the title at about the title's own height.
    final box = buttonHeight * 0.44;
    return SizedBox(
      height: buttonHeight,
      child: Padding(
        padding: const EdgeInsetsDirectional.only(end: 2),
        child: Center(
          child: CustomPaint(
            size: Size.square(box),
            painter: _PathPainter(
              const [(_appleLogoPlaceholder, null)],
              const Size.square(24),
              color,
            ),
          ),
        ),
      ),
    );
  }
}

/// PLACEHOLDER (see [_AppleLogo]): the mark this starter drew before Apple's
/// artwork was available, in a 24 × 24 box. Not Apple's file. Replace, never
/// redraw.
const String _appleLogoPlaceholder =
    'M16.37 12.6c-.02-2.2 1.8-3.26 1.88-3.31-1.03-1.5-2.62-1.7-3.18-1.73-1.35-.14-2.64.8-3.33.8-.69 0-1.74-.78-2.87-.76-1.47.02-2.83.86-3.59 2.18-1.53 2.66-.39 6.6 1.1 8.75.73 1.05 1.6 2.24 2.73 2.2 1.1-.05 1.51-.71 2.84-.71 1.32 0 1.7.71 2.86.69 1.18-.02 1.93-1.07 2.65-2.13.84-1.22 1.18-2.4 1.2-2.46-.03-.01-2.3-.88-2.32-3.5zM14.2 6.13c.6-.73 1.01-1.75.9-2.76-.87.04-1.92.58-2.54 1.3-.56.64-1.05 1.67-.92 2.66.97.08 1.96-.49 2.56-1.2z';

/// Discord's own symbol: the one path of `Discord-Symbol-White.svg`
/// (`assets/brand_buttons/`, from discord.com/branding), character for
/// character, in its 126.644 × 96 box. Never edit, recolour or crop it; if
/// Discord's file changes, copy the new `d` here.
@visibleForTesting
const String bdDiscordSymbolPath = _discordSymbolWhite;

@visibleForTesting
const Size bdDiscordSymbolSize = _discordSymbolSize;

const Size _discordSymbolSize = Size(126.644, 96);
const String _discordSymbolWhite =
    'M81.15,0c-1.2376,2.1973-2.3489,4.4704-3.3591,6.794-9.5975-1.4396-19.3718-1.4396-28.9945,0-.985-2.3236-2.1216-4.5967-3.3591-6.794-9.0166,1.5407-17.8059,4.2431-26.1405,8.0568C2.779,32.5304-1.6914,56.3725.5312,79.8863c9.6732,7.1476,20.5083,12.603,32.0505,16.0884,2.6014-3.4854,4.8998-7.1981,6.8698-11.0623-3.738-1.3891-7.3497-3.1318-10.8098-5.1523.9092-.6567,1.7932-1.3386,2.6519-1.9953,20.281,9.547,43.7696,9.547,64.0758,0,.8587.7072,1.7427,1.3891,2.6519,1.9953-3.4601,2.0457-7.0718,3.7632-10.835,5.1776,1.97,3.8642,4.2683,7.5769,6.8698,11.0623,11.5419-3.4854,22.3769-8.9156,32.0509-16.0631,2.626-27.2771-4.496-50.9172-18.817-71.8548C98.9811,4.2684,90.1918,1.5659,81.1752.0505l-.0252-.0505ZM42.2802,65.4144c-6.2383,0-11.4159-5.6575-11.4159-12.6535s4.9755-12.6788,11.3907-12.6788,11.5169,5.708,11.4159,12.6788c-.101,6.9708-5.026,12.6535-11.3907,12.6535ZM84.3576,65.4144c-6.2637,0-11.3907-5.6575-11.3907-12.6535s4.9755-12.6788,11.3907-12.6788,11.4917,5.708,11.3906,12.6788c-.101,6.9708-5.026,12.6535-11.3906,12.6535Z';

/// Marks for providers with no rules of their own, in a 24 × 24 box, drawn
/// in the screen's text colour.
const Map<BdOAuthProvider, List<String>> _neutralMarks = {
  BdOAuthProvider.github: [
    'M12 .5a11.5 11.5 0 0 0-3.64 22.41c.58.1.79-.25.79-.56v-2c-3.2.7-3.88-1.37-3.88-1.37-.52-1.33-1.28-1.69-1.28-1.69-1.05-.71.08-.7.08-.7 1.16.08 1.77 1.19 1.77 1.19 1.03 1.77 2.7 1.26 3.36.96.1-.75.4-1.26.73-1.55-2.55-.29-5.24-1.28-5.24-5.68 0-1.26.45-2.28 1.19-3.09-.12-.29-.52-1.46.11-3.04 0 0 .97-.31 3.17 1.18a10.9 10.9 0 0 1 5.77 0c2.2-1.49 3.17-1.18 3.17-1.18.63 1.58.23 2.75.11 3.04.74.81 1.19 1.83 1.19 3.09 0 4.41-2.69 5.38-5.26 5.67.41.36.78 1.06.78 2.14v3.17c0 .31.21.67.8.56A11.5 11.5 0 0 0 12 .5z',
  ],
};

/// Draws SVG path data, scaled from its own box to the widget's size.
class _PathPainter extends CustomPainter {
  _PathPainter(this.parts, this.box, this.color);

  /// Each path's `d`, and its own fill (null: [color]).
  final List<(String, Color?)> parts;

  /// The artwork's viewBox.
  final Size box;
  final Color color;

  static final Map<String, Path> _parsed = {};

  @override
  void paint(Canvas canvas, Size size) {
    canvas.save();
    canvas.scale(size.width / box.width, size.height / box.height);
    for (final (d, fill) in parts) {
      final path = _parsed.putIfAbsent(d, () => BdSvg.parsePath(d));
      canvas.drawPath(
          path,
          Paint()
            ..color = fill ?? color
            ..isAntiAlias = true);
    }
    canvas.restore();
  }

  @override
  bool shouldRepaint(_PathPainter old) =>
      old.box != box ||
      old.color != color ||
      old.parts.length != parts.length ||
      [for (var i = 0; i < parts.length; i++) old.parts[i] != parts[i]]
          .contains(true);
}

bool _licenceRegistered = false;

/// Google Sans is under the SIL Open Font License, which travels with the
/// font: the text is bundled beside it and shown on the app's licences page.
void _registerGoogleSansLicence() {
  if (_licenceRegistered) return;
  _licenceRegistered = true;
  LicenseRegistry.addLicense(() async* {
    final text = await rootBundle
        .loadString('packages/$_package/fonts/GoogleSans-OFL.txt');
    yield LicenseEntryWithLineBreaks(const ['Google Sans'], text);
  });
}

import 'dart:math';

import 'package:businessdash_sdk/businessdash_sdk.dart';
// ignore: deprecated_member_use
import 'package:flutter/material.dart';

// The Plans page's parts. PlansPage lays them out; each takes plain values, so
// you can move, restyle, drop or replace any of them. What a plan's price and
// features read comes from plans.dart in businessdash_sdk.

class PlansHeader extends StatelessWidget {
  const PlansHeader({super.key, required this.sells});

  final bool sells;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    return Column(
      spacing: 6,
      children: [
        Semantics(
          header: true,
          child: Text(sells ? 'Choose your plan' : 'Our plans',
              style: theme.textTheme.headlineMedium,
              textAlign: TextAlign.center),
        ),
        Text(
          sells
              ? 'Payment is handled securely by Stripe.'
              : 'What each plan includes.',
          style: TextStyle(color: theme.colorScheme.onSurfaceVariant),
          textAlign: TextAlign.center,
        ),
      ],
    );
  }
}

class SamplePlansNotice extends StatelessWidget {
  const SamplePlansNotice({super.key});

  @override
  Widget build(BuildContext context) => const _PlansNote(
      'These are sample plans. Publish yours in Business Dash under Store, then Plans, and they appear here.');
}

/// This copy of the app doesn't sell plans. No price, no link, and nowhere
/// else to buy one: the app stores' rules.
class PlansNotSoldHere extends StatelessWidget {
  const PlansNotSoldHere({super.key, required this.signedIn});

  final bool signedIn;

  @override
  Widget build(BuildContext context) => _PlansNote(signedIn
      ? "Plans can't be bought in this app."
      : "Plans can't be bought in this app. Already have one? Sign in from the Account tab to use it here.");
}

class _PlansNote extends StatelessWidget {
  const _PlansNote(this.text);

  final String text;

  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    return DecoratedBox(
      decoration: BoxDecoration(
          color: colors.secondaryContainer,
          borderRadius: BorderRadius.circular(12)),
      child: Padding(
        padding: const EdgeInsets.all(14),
        child: Text(text, style: TextStyle(color: colors.onSecondaryContainer)),
      ),
    );
  }
}

/// The plan the customer already has.
class HeldPlanBanner extends StatelessWidget {
  const HeldPlanBanner({super.key, required this.plan});

  final PlanSummary plan;

  @override
  Widget build(BuildContext context) => Card.outlined(
        margin: EdgeInsets.zero,
        child: Padding(
          padding: const EdgeInsets.all(16),
          child: Row(
            spacing: 12,
            children: [
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  spacing: 2,
                  children: [
                    Text('Your plan: ${plan.name}',
                        style: Theme.of(context).textTheme.titleMedium),
                    Text(plan.note),
                  ],
                ),
              ),
              _PlanBadge(plan.badge, strong: !plan.cancelPending),
            ],
          ),
        ),
      );
}

class PlanPeriodPicker extends StatelessWidget {
  const PlanPeriodPicker(
      {super.key, required this.period, required this.onSelect});

  final PlanPeriod period;
  final ValueChanged<PlanPeriod> onSelect;

  @override
  Widget build(BuildContext context) => SegmentedButton<PlanPeriod>(
        segments: [
          for (final each in PlanPeriod.values)
            ButtonSegment(value: each, label: Text(each.label)),
        ],
        selected: {period},
        onSelectionChanged: (chosen) => onSelect(chosen.first),
      );
}

/// The cards: one column on a phone, up to three side by side when there's
/// room, each row at one height.
class PlanCards extends StatelessWidget {
  const PlanCards({
    super.key,
    required this.page,
    required this.sells,
    required this.signedIn,
    required this.onChoose,
    this.busyPlanId,
  });

  final PlanPage page;
  final bool sells;
  final bool signedIn;
  final String? busyPlanId;
  final void Function(String planId, String priceId) onChoose;

  @override
  Widget build(BuildContext context) => LayoutBuilder(
        builder: (context, box) {
          final plans = page.plans;
          final fit = (box.maxWidth + 16) ~/ (250 + 16);
          final columns = max(1, min(fit, min(3, plans.length)));
          return Column(
            spacing: 16,
            children: [
              for (var start = 0; start < plans.length; start += columns)
                IntrinsicHeight(
                  child: Row(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    spacing: 16,
                    children: [
                      // A short last row keeps its cards as wide as the others.
                      for (var i = start; i < start + columns; i++)
                        Expanded(
                          child: i < plans.length
                              ? _card(plans[i])
                              : const SizedBox.shrink(),
                        ),
                    ],
                  ),
                ),
            ],
          );
        },
      );

  Widget _card(PlanView plan) => PlanCard(
        plan: plan,
        isSample: page.isSample,
        sells: sells,
        signedIn: signedIn,
        busy: busyPlanId == plan.id,
        onChoose: page.isSample || busyPlanId != null
            ? null
            : (priceId) => onChoose(plan.id, priceId),
      );
}

class PlanCard extends StatelessWidget {
  const PlanCard({
    super.key,
    required this.plan,
    required this.sells,
    required this.signedIn,
    this.isSample = false,
    this.busy = false,
    this.onChoose,
  });

  final PlanView plan;
  final bool isSample;
  final bool sells;
  final bool signedIn;
  final bool busy;

  /// Null disables the buttons.
  final ValueChanged<String>? onChoose;

  VoidCallback? _choose(PlanPriceView price) =>
      onChoose == null ? null : () => onChoose!(price.id);

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final colors = theme.colorScheme;
    final price = plan.price;
    final quiet = TextStyle(color: colors.onSurfaceVariant);
    final small = theme.textTheme.bodySmall?.merge(quiet);
    const wide = ButtonStyle(
        minimumSize: WidgetStatePropertyAll(Size.fromHeight(48)),
        padding: WidgetStatePropertyAll(
            EdgeInsets.symmetric(horizontal: 16, vertical: 10)));
    return Card.outlined(
      margin: EdgeInsets.zero,
      shape: RoundedRectangleBorder(
        borderRadius: BorderRadius.circular(12),
        side: plan.isFeatured
            ? BorderSide(color: colors.primary, width: 2)
            : BorderSide(color: colors.outlineVariant),
      ),
      child: Padding(
        padding: const EdgeInsets.all(20),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: 12,
          children: [
            Wrap(
              alignment: WrapAlignment.spaceBetween,
              crossAxisAlignment: WrapCrossAlignment.center,
              spacing: 8,
              runSpacing: 4,
              children: [
                Semantics(
                    header: true,
                    child: Text(plan.name, style: theme.textTheme.titleLarge)),
                if (plan.isFeatured)
                  const _PlanBadge('Most popular', strong: true),
              ],
            ),
            if (plan.tagline case final tagline?) Text(tagline, style: quiet),
            if (sells && price != null)
              Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                spacing: 4,
                children: [
                  Text('${price.amount}${price.per}',
                      style: theme.textTheme.titleLarge
                          ?.copyWith(fontWeight: FontWeight.bold)),
                  for (final line
                      in [plan.perPerson, price.promotion, plan.trial].nonNulls)
                    Text(line, style: small),
                ],
              ),
            if (plan.description case final description?) Text(description),
            for (final feature in plan.features) _PlanFeatureRow(feature),
            if (sells) ...[
              const Spacer(),
              if (price != null)
                FilledButton(
                  style: wide,
                  onPressed: _choose(price),
                  child: Text(
                      isSample
                          ? 'Sample'
                          : busy
                              ? 'Opening checkout…'
                              : signedIn
                                  ? 'Choose ${plan.name}'
                                  : 'Sign in to choose',
                      textAlign: TextAlign.center),
                ),
              for (final other in plan.otherPrices) ...[
                const Divider(height: 1),
                Text('${other.label}: ${other.amount}${other.per}',
                    style: theme.textTheme.titleSmall),
                if (other.promotion case final promotion?)
                  Text(promotion, style: small),
                OutlinedButton(
                  style: wide,
                  onPressed: _choose(other),
                  child: Text(
                      signedIn || isSample
                          ? 'Choose ${other.label}'
                          : 'Sign in to choose ${other.label}',
                      textAlign: TextAlign.center),
                ),
              ],
            ],
          ],
        ),
      ),
    );
  }
}

class _PlanFeatureRow extends StatelessWidget {
  const _PlanFeatureRow(this.feature);

  final SubscriptionPlanFeature feature;

  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    return Row(
      spacing: 8,
      children: [
        Icon(Icons.check,
            size: 18,
            color: feature.comingSoon ? colors.outline : colors.primary),
        Expanded(
          child: Wrap(
            crossAxisAlignment: WrapCrossAlignment.center,
            spacing: 8,
            runSpacing: 4,
            children: [
              Text(feature.text),
              if (feature.comingSoon)
                const _PlanBadge('Coming soon', strong: false),
            ],
          ),
        ),
      ],
    );
  }
}

class _PlanBadge extends StatelessWidget {
  const _PlanBadge(this.text, {required this.strong});

  final String text;
  final bool strong;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final colors = theme.colorScheme;
    return DecoratedBox(
      decoration: BoxDecoration(
        color:
            strong ? colors.primaryContainer : colors.surfaceContainerHighest,
        borderRadius: BorderRadius.circular(999),
      ),
      child: Padding(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
        child: Text(text,
            style: theme.textTheme.labelMedium?.copyWith(
                color: strong
                    ? colors.onPrimaryContainer
                    : colors.onSurfaceVariant)),
      ),
    );
  }
}

/// What each plan includes, side by side. It scrolls sideways inside its card
/// when the plans don't fit.
class PlanComparison extends StatelessWidget {
  const PlanComparison({super.key, required this.page});

  final PlanPage page;

  /// The plan lists it, but customers don't have it yet.
  static bool _comingSoon(PlanView plan, String text) => plan.features
      .any((feature) => feature.text == text && feature.comingSoon);

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final colors = theme.colorScheme;
    final head = theme.textTheme.titleSmall;
    // Larger text gets wider columns.
    final scaler = MediaQuery.textScalerOf(context);
    final first = min(scaler.scale(150), 220.0);
    final narrowest = scaler.scale(100);
    Widget cell(Widget child) => Padding(
        padding: const EdgeInsets.symmetric(vertical: 10, horizontal: 4),
        child: child);
    return Card.outlined(
      margin: EdgeInsets.zero,
      child: Padding(
        padding: const EdgeInsets.all(20),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: 12,
          children: [
            Semantics(
                header: true,
                child:
                    Text('Compare plans', style: theme.textTheme.titleLarge)),
            LayoutBuilder(
              builder: (context, box) => SingleChildScrollView(
                scrollDirection: Axis.horizontal,
                child: Table(
                  columnWidths: {0: FixedColumnWidth(first)},
                  // Wide enough for every plan, never narrower than the card.
                  defaultColumnWidth: FixedColumnWidth(
                      max(narrowest, (box.maxWidth - first) / page.plans.length)),
                  defaultVerticalAlignment: TableCellVerticalAlignment.middle,
                  border: TableBorder(
                      horizontalInside:
                          BorderSide(color: colors.outlineVariant)),
                  children: [
                    TableRow(children: [
                      cell(Text('Feature', style: head)),
                      for (final plan in page.plans)
                        cell(Text(plan.name,
                            style: head, textAlign: TextAlign.center)),
                    ]),
                    for (final row in page.comparison)
                      TableRow(children: [
                        cell(Text(row.text)),
                        for (final (i, has) in row.included.indexed)
                          if (_comingSoon(page.plans[i], row.text))
                            cell(Text('Coming soon',
                                style: theme.textTheme.labelMedium
                                    ?.copyWith(color: colors.onSurfaceVariant),
                                textAlign: TextAlign.center,
                                semanticsLabel:
                                    'Coming soon to ${page.plans[i].name}'))
                          else
                            cell(Icon(
                              has ? Icons.check : Icons.remove,
                              size: 18,
                              color: has
                                  ? colors.primary
                                  : colors.onSurfaceVariant,
                              semanticLabel: has
                                  ? 'Included in ${page.plans[i].name}'
                                  : 'Not in ${page.plans[i].name}',
                            )),
                      ]),
                  ],
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}

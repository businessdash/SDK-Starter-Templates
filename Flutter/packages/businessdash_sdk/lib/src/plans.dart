import 'models.dart';
import 'money.dart';

/// How often to show prices for.
enum PlanPeriod {
  month('Monthly'),
  year('Yearly');

  const PlanPeriod(this.label);

  final String label;

  bool _matches(SubscriptionPlanPrice price) =>
      price.kind == 'recurring' &&
      price.interval == name &&
      price.intervalCount == 1;
}

/// One way to pay, written out.
class PlanPriceView {
  PlanPriceView._(SubscriptionPlanPrice price)
      : id = price.id,
        label = price.label,
        amount = Money.cents(price.amountCents, currency: price.currency),
        per = price.kind == 'one_time'
            ? ' once'
            : price.intervalCount > 1
                ? '/${price.intervalCount} ${price.interval}s'
                : '/${price.interval}',
        promotion = price.promotion;

  /// Pass as `priceId` to `startPlanCheckout`.
  final String id;

  /// "Monthly", "Lifetime".
  final String label;

  /// "$49.00"
  final String amount;

  /// "/month", "/3 months", " once". Goes right after the amount.
  final String per;

  /// "50% off for 3 months, then $49.00/month", applied with no code.
  final String? promotion;
}

/// One plan, ready to show.
class PlanView {
  PlanView._(this._plan, SubscriptionPlanPrice? shown, bool switches)
      : price = shown == null ? null : PlanPriceView._(shown),
        perPerson = _perPerson(_plan.perUnit, shown),
        otherPrices = [
          for (final price in _plan.prices)
            if (price != shown &&
                !(switches &&
                    PlanPeriod.values.any((each) => each._matches(price))))
              PlanPriceView._(price),
        ],
        features = _plan.features.isNotEmpty
            ? _plan.features
            : [
                for (final text in _plan.highlights)
                  SubscriptionPlanFeature(text)
              ];

  final SubscriptionPlan _plan;

  String get id => _plan.id;
  String get name => _plan.name;
  String? get tagline => _text(_plan.tagline);
  String? get description => _text(_plan.description);
  bool get isFeatured => _plan.isFeatured;

  /// "14-day free trial"
  String? get trial {
    final days = _plan.trialDays ?? 0;
    return days > 0 ? '$days-day free trial' : null;
  }

  /// "$5.00 per rep, at least 3"
  final String? perPerson;
  final PlanPriceView? price;

  /// Ways to pay the Monthly / Yearly switch doesn't reach (lifetime).
  final List<PlanPriceView> otherPrices;
  final List<SubscriptionPlanFeature> features;

  static String? _text(String? value) =>
      value == null || value.trim().isEmpty ? null : value;

  static String? _perPerson(
      SubscriptionPlanPerUnit? unit, SubscriptionPlanPrice? shown) {
    if (unit == null || shown == null) return null;
    final amount = Money.cents(unit.amountCents, currency: shown.currency);
    final added = unit.basis == 'added' ? 'plus ' : '';
    final least = unit.minimum > 1 ? ', at least ${unit.minimum}' : '';
    return '$added$amount per ${unit.name}$least';
  }
}

/// What a plans screen shows. The same rules as the JS SDK's `planPage`.
class PlanPage {
  const PlanPage._(
      {required this.plans,
      required this.isSample,
      required this.period,
      required this.switches,
      required this.comparison});

  /// From `subscriptionPlans()`. With no plans published you get the made-up
  /// ones. Only pass what BD answered: when the call fails, show the error, or
  /// an outage would put made-up prices in front of customers.
  factory PlanPage.of(List<SubscriptionPlan> published,
      {PlanPeriod period = PlanPeriod.month}) {
    final source = published.isEmpty ? samplePlans : published;
    final prices = source.expand((plan) => plan.prices);
    final switches =
        PlanPeriod.values.every((each) => prices.any(each._matches));
    final shown = switches ? period : PlanPeriod.month;
    final plans = [
      for (final plan in source)
        PlanView._(plan, _priceFor(plan, shown), switches),
    ];
    final texts = {
      for (final plan in plans)
        for (final feature in plan.features) feature.text,
    };
    return PlanPage._(
      plans: plans,
      isSample: published.isEmpty,
      period: shown,
      switches: switches,
      comparison: [
        for (final text in texts)
          (
            text: text,
            included: [
              for (final plan in plans)
                plan.features.any((feature) => feature.text == text),
            ],
          ),
      ],
    );
  }

  final List<PlanView> plans;

  /// True for the made-up plans: say so, and don't open checkout.
  final bool isSample;
  final PlanPeriod period;

  /// Whether there's anything for a Monthly / Yearly switch to switch.
  final bool switches;

  /// One row per feature, and whether each plan (in order) has it.
  final List<({String text, List<bool> included})> comparison;

  static SubscriptionPlanPrice? _priceFor(
          SubscriptionPlan plan, PlanPeriod period) =>
      plan.prices.where(period._matches).firstOrNull ??
      plan.prices.where((price) => price.isDefault).firstOrNull ??
      plan.prices.firstOrNull;
}

const _pro = [
  SubscriptionPlanFeature('10 users'),
  SubscriptionPlanFeature('Core features'),
  SubscriptionPlanFeature('Advanced reports'),
  SubscriptionPlanFeature('Priority support'),
];

/// Made-up plans, the same in every starter. They go away by themselves when
/// the first plan is published in Business Dash (Store, then Plans).
const samplePlans = [
  SubscriptionPlan(
    id: 'sample-starter',
    name: 'Starter',
    tagline: 'For trying things out',
    description: 'The essentials for one person getting set up.',
    features: [
      SubscriptionPlanFeature('1 user'),
      SubscriptionPlanFeature('Core features'),
      SubscriptionPlanFeature('Email support'),
    ],
    prices: [
      SubscriptionPlanPrice(
          id: 'sample-starter-month',
          label: 'Monthly',
          interval: 'month',
          amountCents: 1900,
          isDefault: true),
      SubscriptionPlanPrice(
          id: 'sample-starter-year',
          label: 'Annual',
          interval: 'year',
          amountCents: 19000),
    ],
  ),
  SubscriptionPlan(
    id: 'sample-pro',
    name: 'Pro',
    tagline: 'For growing teams',
    description: 'More room, more people and faster help.',
    isFeatured: true,
    trialDays: 14,
    features: _pro,
    prices: [
      SubscriptionPlanPrice(
          id: 'sample-pro-month',
          label: 'Monthly',
          interval: 'month',
          amountCents: 4900,
          isDefault: true),
      SubscriptionPlanPrice(
          id: 'sample-pro-year',
          label: 'Annual',
          interval: 'year',
          amountCents: 49000),
    ],
  ),
  SubscriptionPlan(
    id: 'sample-lifetime',
    name: 'Lifetime',
    tagline: 'Pay once, keep it',
    description: 'Everything in Pro with a single payment.',
    features: _pro,
    prices: [
      SubscriptionPlanPrice(
          id: 'sample-lifetime-once',
          label: 'Lifetime',
          kind: 'one_time',
          amountCents: 99900,
          isDefault: true),
    ],
  ),
];

/// Whether this copy of the app may send a customer to web checkout for a plan.
enum PlanCheckout {
  browser,
  off;

  /// Only `browser` turns it on: a typo must not break a store's rules.
  static PlanCheckout parse(String? setting) =>
      setting?.trim().toLowerCase() == 'browser' ? browser : off;
}

import 'dart:convert';

import 'package:businessdash_sdk/businessdash_sdk.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:test/test.dart';

BdClient _client(http.Response Function(http.Request) answer) => BdClient(
      host: Uri.parse('https://bd.test'),
      publishableKey: 'pk_test',
      siteId: 's1',
      httpClient: MockClient((request) async => answer(request)),
    );

const _gold = SubscriptionPlan(
  id: 'p1',
  name: 'Gold',
  highlights: ['Everything'],
  perUnit: SubscriptionPlanPerUnit(
      name: 'rep', amountCents: 500, minimum: 3, basis: 'added'),
  prices: [
    SubscriptionPlanPrice(
        id: 'm',
        label: 'Monthly',
        interval: 'month',
        amountCents: 2500,
        isDefault: true),
    SubscriptionPlanPrice(
        id: 'q',
        label: 'Quarterly',
        interval: 'month',
        intervalCount: 3,
        amountCents: 7000),
    SubscriptionPlanPrice(
        id: 'l', label: 'Lifetime', kind: 'one_time', amountCents: 90000),
  ],
);

List<String> _amounts(Iterable<PlanPriceView?> prices) =>
    [for (final price in prices) '${price!.amount}${price.per}'];

void main() {
  test('samples stand in only while nothing is published', () {
    final samples = PlanPage.of(const []);
    expect(samples.isSample, isTrue);
    expect(
        samples.plans.map((plan) => plan.name), ['Starter', 'Pro', 'Lifetime']);
    expect(PlanPage.of(const [_gold]).isSample, isFalse);
  });

  test("the switch picks a plan's price, and leaves a one-time plan alone", () {
    final year = PlanPage.of(const [], period: PlanPeriod.year);
    expect(year.switches, isTrue);
    expect(_amounts(year.plans.map((plan) => plan.price)),
        [r'$190.00/year', r'$490.00/year', r'$999.00 once']);
    expect(year.plans[1].trial, '14-day free trial');
    expect(year.plans.every((plan) => plan.otherPrices.isEmpty), isTrue);
    expect(year.comparison[2].text, 'Email support');
    expect(year.comparison[2].included, [true, false, false]);
  });

  test("prices the switch can't reach are listed, with the price per person",
      () {
    // Asked for yearly with no yearly price: there's nothing to switch.
    final page = PlanPage.of(const [_gold], period: PlanPeriod.year);
    expect(page.switches, isFalse);
    final plan = page.plans.single;
    expect(plan.price?.id, 'm');
    expect(_amounts(plan.otherPrices), [r'$70.00/3 months', r'$900.00 once']);
    expect(plan.perPerson, r'plus $5.00 per rep, at least 3');
    expect(plan.features.single.text, 'Everything');
    expect(plan.trial, isNull);
  });

  test('web checkout is off unless the setting says browser', () {
    expect(PlanCheckout.parse(' Browser '), PlanCheckout.browser);
    for (final setting in [null, '', 'off', 'true', 'brwser']) {
      expect(PlanCheckout.parse(setting), PlanCheckout.off);
    }
  });

  test('plans are read with their prices', () async {
    final client = _client((request) {
      expect(request.url.queryParameters, {'include': 'prices'});
      return http.Response(
          jsonEncode({
            'items': [
              {
                'id': 'p1',
                'name': 'Gold',
                'description': null,
                'prices': [
                  {
                    'id': 'm',
                    'label': 'Monthly',
                    'kind': 'recurring',
                    'interval': 'month',
                    'intervalCount': 1,
                    'amountCents': 2500,
                    'currency': 'USD',
                    'isDefault': true,
                    'promotion': {'description': 'Half off'},
                  }
                ],
              }
            ]
          }),
          200);
    });
    final plan = PlanPage.of(await client.subscriptionPlans()).plans.single;
    expect(plan.price?.amount, r'$25.00');
    expect(plan.price?.promotion, 'Half off');
  });

  test("an answer that isn't a list of plans is a failure, not samples", () {
    expect(_client((_) => http.Response('{}', 200)).subscriptionPlans(),
        throwsA(isA<BdDecodingException>()));
  });

  test('checkout carries the session and the price', () async {
    final client = _client((request) {
      expect(request.url.path, '/api/package/v1/subscriptions/p1/checkout');
      expect(request.headers['X-BD-Session-Token'], 'tok');
      expect(jsonDecode(request.body),
          {'priceId': 'm', 'successUrl': 'app://ok', 'cancelUrl': 'app://no'});
      return http.Response(
          '{"sessionId":"cs","stripeUrl":"https://checkout.stripe.com/x"}',
          200);
    });
    final session = await client.startPlanCheckout('p1',
        priceId: 'm',
        successUrl: 'app://ok',
        cancelUrl: 'app://no',
        sessionToken: 'tok');
    expect(session.stripeUrl, 'https://checkout.stripe.com/x');
  });
}

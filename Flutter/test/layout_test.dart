import 'package:bd_starter/ui/app_state.dart';
import 'package:bd_starter/ui/shop_parts.dart';
import 'package:bd_starter/ui/store_parts.dart';
import 'package:businessdash_sdk/businessdash_sdk.dart';
// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

const _long = 'Donaudampfschifffahrtsgesellschaftskapitaensmuetze';

/// The store and the cart with long names and big prices: a small phone,
/// large text (the test font is about twice as wide as a real one), and a
/// tablet. An overflow fails the test.
void main() {
  for (final (width, text) in [(320.0, 1.0), (375.0, 1.5), (820.0, 1.0)]) {
    testWidgets('the store and the cart fit $width wide, text at $text',
        (tester) async {
      tester.view.devicePixelRatio = 1;
      tester.view.physicalSize = Size(width, 3000);
      tester.platformDispatcher.textScaleFactorTestValue = text;
      addTearDown(tester.view.reset);
      addTearDown(tester.platformDispatcher.clearAllTestValues);
      final handle = tester.ensureSemantics();

      final products = [
        for (var i = 0; i < 3; i++)
          Product.fromJson({
            'id': 'p$i',
            'name': i == 1 ? 'Cup' : '$_long $i',
            'cheapestPriceCents': 124999900,
            'comparePriceCents': 156249900,
            'hasMultipleVariants': true,
            'isBestSeller': true,
            'isNew': true,
            'isOnSale': true,
            'isLowStock': true,
            'avgRating': 4.5,
            'reviewCount': 12840,
          }),
      ];
      await tester.pumpWidget(MaterialApp(
        builder: (context, child) => AppScope(state: AppState(), child: child!),
        home: Scaffold(
          body: CustomScrollView(slivers: [
            SliverProductGrid(products: products),
            SliverToBoxAdapter(
              child: ProductRail(title: 'Recently viewed', products: [
                for (final product in products) SavedProduct.fromCard(product)
              ]),
            ),
            SliverToBoxAdapter(
              child: CartLine(
                item: CartItem.fromJson({
                  'id': 'l1',
                  'name': _long,
                  'variantTitle': 'Hand-oiled American black walnut',
                  'quantity': 120,
                  'unitPrice': 1249999,
                  'subtotal': 149999880,
                }),
                currency: 'USD',
                onDecrease: () {},
                onIncrease: () {},
                onRemove: () {},
              ),
            ),
            SliverToBoxAdapter(
              child: CartSummaryBar(
                  subtotal: 149999880,
                  currency: 'USD',
                  onClear: () {},
                  onCheckout: () {}),
            ),
          ]),
        ),
      ));

      expect(tester.takeException(), isNull);
      await expectLater(tester, meetsGuideline(androidTapTargetGuideline));
      handle.dispose();
    });
  }
}

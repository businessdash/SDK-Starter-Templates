import 'package:bd_starter/ui/post_body.dart';
import 'package:businessdash_forms/businessdash_forms.dart';
import 'package:businessdash_sdk/businessdash_sdk.dart';
// ignore: deprecated_member_use
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  const html =
      '<figure><img src="https://img.example/a.jpg" alt="Oven" class="bd-img-half bd-img-left">'
      '<figcaption>Our oven</figcaption></figure>'
      '<p>We bake from <strong>four</strong>.</p><h3>Small</h3><p>Two</p><h2>Next</h2>'
      '<img src="https://img.example/b.jpg" alt="Old">';

  Future<void> show(WidgetTester tester, double width) async {
    tester.view.physicalSize = Size(width, 2400);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.reset);
    await tester.pumpWidget(MaterialApp(
      home: Scaffold(
        body: SingleChildScrollView(
          child: PostBody(blocks: PostBlocks.from(html), slug: 'spring'),
        ),
      ),
    ));
  }

  testWidgets("a post's picture sits at the writer's width and side",
      (tester) async {
    await show(tester, 900);
    final picture = tester.widget<BdWrappedImage>(find.byType(BdWrappedImage));
    expect(picture.size, BdWrappedImageSize.half);
    expect(picture.side, BdWrappedImageSide.start);
    // The text and the smaller heading go around it, keeping their looks.
    expect(
        picture.textSpan!.toPlainText(), 'We bake from four.\n\nSmall\n\nTwo');
    // Its caption stays under it, beside the text.
    expect(picture.caption!.toPlainText(), 'Our oven');
    expect(find.text('We bake from four.'), findsNothing);
    // A section heading starts below it, and a picture from before is as it
    // was.
    expect(find.text('Next'), findsOneWidget);
    expect(find.byType(BdWrappedImage), findsOneWidget);
  });

  testWidgets('on a phone the picture is full width and the text follows it',
      (tester) async {
    await show(tester, 390);
    final picture = tester.widget<BdWrappedImage>(find.byType(BdWrappedImage));
    expect(picture.textSpan, isNull);
    expect(picture.text, isEmpty);
    expect(find.text('We bake from four.'), findsOneWidget);
    expect(find.text('Small'), findsOneWidget);
    expect(tester.getSize(find.byType(BdWrappedImage)).width, 390);
  });
}

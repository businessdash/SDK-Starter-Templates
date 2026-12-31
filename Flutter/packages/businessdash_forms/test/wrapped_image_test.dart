import 'package:businessdash_forms/businessdash_forms.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  final text = List.filled(30, 'We bake from four in the morning.').join(' ');

  Future<void> show(WidgetTester tester, double width,
      {BdWrappedImageSide side = BdWrappedImageSide.end, String? words}) async {
    tester.view.physicalSize = Size(width, 3000);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.reset);
    await tester.pumpWidget(Directionality(
      textDirection: TextDirection.ltr,
      child: Align(
        alignment: Alignment.topLeft,
        child: BdWrappedImage(
          image:
              const ColoredBox(key: Key('picture'), color: Color(0xFF0000FF)),
          aspectRatio: 2,
          side: side,
          text: words ?? text,
          style: const TextStyle(fontSize: 14),
        ),
      ),
    ));
  }

  List<String> parts(WidgetTester tester) =>
      tester.widgetList<Text>(find.byType(Text)).map((t) => t.data!).toList();

  testWidgets('wraps beside the picture, then underneath, losing nothing',
      (tester) async {
    await show(tester, 900);
    expect(parts(tester), hasLength(2));
    expect(parts(tester).join(' '), text);
    final picture = tester.getRect(find.byKey(const Key('picture')));
    expect(picture, const Rect.fromLTWH(450, 0, 450, 225));
    final below = tester.getRect(find.byType(Text).last);
    expect(below.left, 0);
    expect(below.width, 900);
    expect(below.top, greaterThanOrEqualTo(picture.bottom));
    // No more than about a line of empty space under the picture.
    expect(below.top - picture.bottom, lessThan(12 + 14 * 2));
  });

  testWidgets('sits on the other side', (tester) async {
    await show(tester, 900, side: BdWrappedImageSide.start);
    expect(tester.getTopLeft(find.byKey(const Key('picture'))), Offset.zero);
    expect(tester.getTopLeft(find.byType(Text).first).dx, 474);
  });

  testWidgets('on a phone the picture is full width with the text under it',
      (tester) async {
    await show(tester, 390);
    expect(tester.getRect(find.byKey(const Key('picture'))),
        const Rect.fromLTWH(0, 0, 390, 195));
    expect(parts(tester), [text]);
    expect(tester.getTopLeft(find.byType(Text)), const Offset(0, 207));
  });

  testWidgets('a caption goes under the picture, and the words below both',
      (tester) async {
    tester.view.physicalSize = const Size(900, 3000);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.reset);
    await tester.pumpWidget(Directionality(
      textDirection: TextDirection.ltr,
      child: Align(
        alignment: Alignment.topLeft,
        child: BdWrappedImage(
          image:
              const ColoredBox(key: Key('picture'), color: Color(0xFF0000FF)),
          aspectRatio: 2,
          text: text,
          style: const TextStyle(fontSize: 14),
          caption: const TextSpan(text: 'Our oven'),
          captionStyle: const TextStyle(fontSize: 12),
        ),
      ),
    ));
    final picture = tester.getRect(find.byKey(const Key('picture')));
    expect(picture, const Rect.fromLTWH(450, 0, 450, 225));
    final caption = tester.getRect(find.text('Our oven', findRichText: true));
    expect(caption.top, picture.bottom + 8);
    expect(caption.center.dx, closeTo(picture.center.dx, 1));
    final words = find.byWidgetPredicate((w) => w is Text && w.data != null);
    expect(tester.widgetList(words), hasLength(2));
    expect(
        tester.getRect(words.last).top, greaterThanOrEqualTo(caption.bottom));
  });

  testWidgets('short text stays beside the picture', (tester) async {
    await show(tester, 900, words: 'Hello there.');
    expect(parts(tester), ['Hello there.']);
  });

  testWidgets('words with their own looks keep them on both sides of the break',
      (tester) async {
    tester.view.physicalSize = const Size(900, 3000);
    tester.view.devicePixelRatio = 1;
    addTearDown(tester.view.reset);
    const bold = TextStyle(fontWeight: FontWeight.w700);
    await tester.pumpWidget(Directionality(
      textDirection: TextDirection.ltr,
      child: Align(
        alignment: Alignment.topLeft,
        child: BdWrappedImage(
          image: const ColoredBox(color: Color(0xFF0000FF)),
          aspectRatio: 2,
          textSpan: TextSpan(children: [
            TextSpan(text: text),
            TextSpan(text: ' $text', style: bold),
          ]),
          style: const TextStyle(fontSize: 14),
        ),
      ),
    ));
    final shown = tester
        .widgetList<Text>(find.byType(Text))
        .map((t) => t.textSpan!)
        .toList();
    expect(shown, hasLength(2));
    expect(shown.map((span) => span.toPlainText()).join(' '), '$text $text');
    // The second half of the words is bold, and all of it is under the picture.
    final under = shown.last as TextSpan;
    final styles = <TextStyle?>[];
    under.visitChildren((span) {
      if (span is TextSpan && (span.text ?? '').isNotEmpty) {
        styles.add(span.style);
      }
      return true;
    });
    expect(styles.last, bold);
  });

  testWidgets('with no words it is the picture alone', (tester) async {
    await show(tester, 390, words: '');
    expect(find.byType(Text), findsNothing);
    expect(tester.getSize(find.byType(BdWrappedImage)), const Size(390, 195));
  });
}

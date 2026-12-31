import 'dart:convert';
import 'dart:io';

import 'package:businessdash_sdk/businessdash_sdk.dart';
import 'package:test/test.dart';

/// A post's pictures at the writer's width and side.
/// `wrapped-image-parity.json` holds the SDK's answers; the Swift, Kotlin,
/// React Native and Windows apps replay the same file.
void main() {
  final answers = jsonDecode(
          File('test/fixtures/wrapped-image-parity.json').readAsStringSync())
      as Map<String, Object?>;

  PostPictureLayout layout(Map<String, Object?> json) => PostPictureLayout(
        PostPictureSize.values.firstWhere((each) => each.css == json['size']),
        PostPictureSide.values.byName(json['side']! as String),
      );

  test("reads a picture's width and side as the SDK does", () {
    expect(answers['collapseBelow'], PostPictureLayout.collapseBelow);
    final cases = (answers['classes']! as List).cast<Map<String, Object?>>();
    expect(cases.length, greaterThanOrEqualTo(16));
    final misses = [
      for (final each in cases)
        if (PostPictureLayout.fromClasses(each['classes'] as String?) !=
            switch (each['layout']) {
              final Map<String, Object?> want => layout(want),
              _ => null,
            })
          '${each['classes']}: want ${each['layout']}, got '
              '${PostPictureLayout.fromClasses(each['classes'] as String?)}',
    ];
    expect(misses, isEmpty);
  });

  test('puts a picture in a column as the SDK does', () {
    final cases = (answers['fits']! as List).cast<Map<String, Object?>>();
    expect(cases.length, greaterThanOrEqualTo(12));
    final misses = <String>[];
    for (final each in cases) {
      final want = each['fit']! as Map<String, Object?>;
      final got = layout(each).fit((each['column']! as num).toDouble(),
          collapseBelow: (each['collapseBelow']! as num).toDouble());
      final same =
          (got.width - (want['width']! as num).toDouble()).abs() < 1e-9 &&
              got.side.name == want['side'] &&
              got.wraps == want['wraps'];
      if (!same) misses.add('$each: got $got');
    }
    expect(misses, isEmpty);
  });

  test("a post's pictures carry their layout", () {
    final blocks = PostBlocks.from(
        '<img src="https://img.example/a.jpg" alt="Oven" class="bd-img-third bd-img-left">'
        '<img src="https://img.example/b.jpg" class="bd-img-full">'
        '<img src="https://img.example/c.jpg">');
    expect(blocks, [
      const PostImage('https://img.example/a.jpg', 'Oven',
          layout:
              PostPictureLayout(PostPictureSize.third, PostPictureSide.left)),
      const PostImage('https://img.example/b.jpg', '',
          layout: PostPictureLayout.whole),
      const PostImage('https://img.example/c.jpg', ''),
    ]);
  });

  List<PostRow> rows(String html) => PostLayout.rows(PostBlocks.from(html));
  const picture =
      '<img src="https://img.example/a.jpg" alt="Oven" class="bd-img-half bd-img-left">';

  test('text, smaller headings and lists sit beside the picture', () {
    final all = rows(
        '<figure>$picture<figcaption>Our oven</figcaption></figure>'
        '<p>One</p><h3>Small</h3><ul><li>A</li></ul><p>Two</p><h2>Next</h2><p>Three</p>');
    expect(all, hasLength(3));
    final first = all[0] as PostRowPicture;
    expect(first.layout,
        const PostPictureLayout(PostPictureSize.half, PostPictureSide.left));
    expect(plainText(first.caption!.text), 'Our oven');
    expect(first.beside.map((block) => block.runtimeType), [
      PostParagraph,
      PostHeading,
      PostList,
      PostParagraph,
    ]);
    // A section heading starts below it, and so does everything after.
    expect((all[1] as PostRowBlock).block, isA<PostHeading>());
    expect((all[2] as PostRowBlock).block, isA<PostParagraph>());
  });

  test(
      'a quote, code, a table, a line, a form or another picture starts below it',
      () {
    for (final next in [
      '<blockquote>Q</blockquote>',
      '<pre>code</pre>',
      '<table><tr><td>1</td></tr></table>',
      '<hr>',
      '<div class="bd-form-embed bd-form--x"><a href="https://acme.example/f/x">X</a></div>',
      '<img src="https://img.example/b.jpg" class="bd-img-third bd-img-left">',
    ]) {
      final all = rows('$picture$next<p>After</p>');
      expect((all[0] as PostRowPicture).beside, isEmpty, reason: next);
      expect(all.length, greaterThanOrEqualTo(2), reason: next);
    }
  });

  test('a picture on a line of its own has nothing beside it', () {
    for (final classes in [
      'bd-img-full',
      'bd-img-half bd-img-center',
      'bd-img-third'
    ]) {
      final all = rows(
          '<img src="https://img.example/a.jpg" class="$classes"><p>After</p>');
      expect((all[0] as PostRowPicture).beside, isEmpty, reason: classes);
      expect(all[1], isA<PostRowBlock>(), reason: classes);
    }
  });

  test('two pictures share a row as the SDK says', () {
    final cases = (answers['pairs']! as List).cast<Map<String, Object?>>();
    expect(cases.length, greaterThanOrEqualTo(10));
    for (final each in cases) {
      final first = PostPictureLayout.fromClasses(each['first']! as String)!;
      final second = PostPictureLayout.fromClasses(each['second']! as String)!;
      expect(first.sharesRow(second), each['shareRow'], reason: '$each');
    }
    final all = rows('<img src="https://img.example/a.jpg" class="bd-img-quarter bd-img-left"><img src="https://img.example/b.jpg" class="bd-img-three-quarters bd-img-right"><p>After</p>');
    expect(all, hasLength(2));
    final pair = all[0] as PostRowPair;
    expect(pair.left.layout.size, PostPictureSize.quarter);
    expect(pair.right.layout.size, PostPictureSize.threeQuarters);
    expect(all[1], isA<PostRowBlock>());
  });

  test('a picture from before the choice is a row like any other', () {
    final all =
        rows('<img src="https://img.example/a.jpg" alt="Old"><p>After</p>');
    expect((all[0] as PostRowBlock).block,
        const PostImage('https://img.example/a.jpg', 'Old'));
    expect(all[1], isA<PostRowBlock>());
  });
}

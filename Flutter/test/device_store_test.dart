// [bd-file:devicestore]
import 'package:bd_starter/device_store/device_store.dart';
import 'package:businessdash_sdk/businessdash_sdk.dart';
import 'package:drift/native.dart';
import 'package:flutter_test/flutter_test.dart';

/// The device store keeps each customer's copy apart, queues what they add,
/// and sends it in order, stopping when BusinessDash can't be reached.
void main() {
  late BdDeviceStore store;
  setUp(() => store = BdDeviceStore(NativeDatabase.memory()));
  tearDown(() => store.close());

  List<DataModelRecord> records(List<String> titles) => [
        for (final (i, title) in titles.indexed)
          DataModelRecord(id: 'r$i', fields: {'title': title}),
      ];
  Future<List<String?>> titles(String owner) async => [
        for (final record in await store.records('todos', owner))
          record.string('title'),
      ];

  test("keeps each customer's copy apart and in order", () async {
    await store.replaceRecords(records(['Milk', 'Eggs']), 'todos', 'ana');
    await store.replaceRecords(records(['Bread']), 'todos', 'ben');
    expect(await titles('ana'), ['Milk', 'Eggs']);
    expect(await titles('ben'), ['Bread']);

    // A fresh read replaces the copy rather than adding to it.
    await store.replaceRecords(records(['Eggs']), 'todos', 'ana');
    expect(await titles('ana'), ['Eggs']);
  });

  test('sends queued submissions oldest first with their keys', () async {
    final first = await store.enqueue('todo-form', {'title': 'Milk'}, 'ana');
    final second = await store.enqueue('todo-form', {'title': 'Eggs'}, 'ana');
    await store.enqueue('todo-form', {'title': 'Not mine'}, 'ben');

    final sent = <(String?, String)>[];
    final result = await store.send(
        'ana', (form, data, key) async => sent.add((data['title'], key)));

    expect(result.sent, 2);
    expect(sent, [('Milk', first.id), ('Eggs', second.id)]);
    expect(await store.queued('ana'), isEmpty);
    expect(await store.queued('ben'), hasLength(1));
  });

  test('stops when offline and keeps the rest', () async {
    await store.enqueue('todo-form', {'title': 'Milk'}, 'ana');
    await store.enqueue('todo-form', {'title': 'Eggs'}, 'ana');

    var tries = 0;
    final result = await store.send('ana', (form, data, key) async {
      tries++;
      throw const BdTransportException('offline');
    });

    expect(tries, 1);
    expect(result.waiting, isTrue);
    expect([for (final item in await store.queued('ana')) item.data['title']],
        ['Milk', 'Eggs']);
  });

  test('keeps a refusal with its reason until retried', () async {
    final item = await store.enqueue('todo-form', {'title': ''}, 'ana');
    final result = await store.send(
        'ana',
        (form, data, key) async => throw const BdHttpException(
            status: 422, path: 'forms/todo-form', message: 'Title is required.'));
    expect(result.refused, 1);
    expect((await store.queued('ana')).single.refusal, isNotNull);
    expect(await store.unsentCount('ana'), 0);

    // A refused one isn't sent again on its own...
    var tries = 0;
    await store.send('ana', (form, data, key) async => tries++);
    expect(tries, 0);

    // ...only after retry.
    await store.retry(item.id);
    await store.send('ana', (form, data, key) async => tries++);
    expect(tries, 1);
    expect(await store.queued('ana'), isEmpty);
  });

  test('forgets everything of one customer', () async {
    await store.replaceRecords(records(['Milk']), 'todos', 'ana');
    await store.enqueue('todo-form', {'title': 'Eggs'}, 'ana');
    await store.enqueue('todo-form', {'title': 'Bread'}, 'ben');

    await store.forget('ana');

    expect(await titles('ana'), isEmpty);
    expect(await store.queued('ana'), isEmpty);
    expect(await store.queued('ben'), hasLength(1));
  });

  test('reads an unreachable server as offline', () {
    expect(BdDeviceStore.isUnreachable(const BdTransportException('timeout')),
        isTrue);
    expect(
        BdDeviceStore.isUnreachable(
            const BdHttpException(status: 500, path: 'x')),
        isFalse);
  });
}

// [bd-file:devicestore]
import 'dart:async';
import 'dart:convert';
import 'dart:math';

import 'package:businessdash_sdk/businessdash_sdk.dart';
import 'package:connectivity_plus/connectivity_plus.dart';
import 'package:drift/drift.dart';
import 'package:drift_flutter/drift_flutter.dart';

/// The device store: the sync manager this app was made with.
///
/// It keeps, in Drift (SQLite) on this device:
///
/// * a copy of the custom-table records each signed-in customer last read, so
///   a screen can show them when BusinessDash can't be reached, and
/// * the form submissions they made, until BusinessDash has them, so nothing
///   they add is lost to a dropped connection.
///
/// Nothing here leaves the device except through BusinessDash's API, under the
/// customer's own session, so row-level security still decides what each
/// customer gets. Everything is kept per customer (`owner`: their user id) and
/// forgotten when they sign out.
///
/// What it doesn't do: live updates (a change made elsewhere shows on the next
/// read), or edits and deletes while offline (the starter only adds). See the
/// Sync Managers page in the docs for when a full sync engine is worth it.
class BdDeviceStore {
  BdDeviceStore(QueryExecutor executor) : _db = _DeviceStoreDatabase(executor);

  /// The store on disk, kept between launches.
  factory BdDeviceStore.open() =>
      BdDeviceStore(driftDatabase(name: 'businessdash_device_store'));

  final _DeviceStoreDatabase _db;
  bool _sending = false;

  // ── Records ───────────────────────────────────────────────────────────

  /// The copy of [object]'s records saved for [owner], in the order
  /// BusinessDash listed them.
  Future<List<DataModelRecord>> records(String object, String owner) async {
    final rows = await _db.customSelect(
      'SELECT json FROM stored_records WHERE owner = ? AND object = ? ORDER BY position',
      variables: [Variable.withString(owner), Variable.withString(object)],
    ).get();
    return [
      for (final row in rows)
        if (_decode(row.read<String>('json')) case final json?)
          DataModelRecord.fromJson(json),
    ];
  }

  /// Replaces [owner]'s copy of [object] with what BusinessDash just sent.
  Future<void> replaceRecords(
      List<DataModelRecord> records, String object, String owner) {
    return _db.transaction(() async {
      await _db.customStatement(
          'DELETE FROM stored_records WHERE owner = ? AND object = ?',
          [owner, object]);
      for (final (position, record) in records.indexed) {
        await _db.customStatement(
          'INSERT OR REPLACE INTO stored_records (owner, object, record_id, position, json) VALUES (?, ?, ?, ?, ?)',
          [owner, object, record.id, position, jsonEncode(record.toJson())],
        );
      }
    });
  }

  // ── Queued submissions ────────────────────────────────────────────────

  /// [owner]'s submissions BusinessDash doesn't have yet, oldest first;
  /// [form] narrows them to one form.
  Future<List<BdQueuedItem>> queued(String owner, {String? form}) async {
    final rows = await _db.customSelect(
      'SELECT * FROM queued_submissions WHERE owner = ? ORDER BY queued_at, rowid',
      variables: [Variable.withString(owner)],
    ).get();
    return [
      for (final row in rows)
        if (form == null || row.read<String>('form') == form)
          BdQueuedItem._(row),
    ];
  }

  /// How many of [owner]'s submissions are waiting to be sent (not counting
  /// refused ones).
  Future<int> unsentCount(String owner) async {
    final row = await _db.customSelect(
      'SELECT COUNT(*) AS n FROM queued_submissions WHERE owner = ? AND refusal IS NULL',
      variables: [Variable.withString(owner)],
    ).getSingle();
    return row.read<int>('n');
  }

  /// Saves a submission on the device. Send it with [send].
  Future<BdQueuedItem> enqueue(
      String form, Map<String, String> data, String owner) async {
    final id = _uuid();
    await _db.customStatement(
      'INSERT INTO queued_submissions (id, owner, form, data, queued_at) VALUES (?, ?, ?, ?, ?)',
      [id, owner, form, jsonEncode(data), DateTime.now().millisecondsSinceEpoch],
    );
    return (await queued(owner)).firstWhere((item) => item.id == id);
  }

  /// Takes a submission off the queue without sending it.
  Future<void> remove(String id) =>
      _db.customStatement('DELETE FROM queued_submissions WHERE id = ?', [id]);

  /// Puts a refused submission back in line to be sent again.
  Future<void> retry(String id) => _db.customStatement(
      'UPDATE queued_submissions SET refusal = NULL WHERE id = ?', [id]);

  /// Sends [owner]'s queued submissions, oldest first, each with its queue id
  /// as the Idempotency-Key so a resend after a lost reply can't store it
  /// twice. Stops at the first one that couldn't reach BusinessDash; the rest
  /// wait for the next try. One BusinessDash refused (it broke the form's
  /// rules) is kept with the reason and not sent again until [retry].
  Future<BdSendResult> send(
    String owner,
    Future<void> Function(
            String form, Map<String, String> data, String idempotencyKey)
        submit,
  ) async {
    if (_sending) return const BdSendResult();
    _sending = true;
    var sent = 0;
    var refused = 0;
    try {
      for (final item in await queued(owner)) {
        if (item.refusal != null) continue;
        await _db.customStatement(
            'UPDATE queued_submissions SET attempts = attempts + 1 WHERE id = ?',
            [item.id]);
        try {
          await submit(item.form, item.data, item.id);
          await remove(item.id);
          sent++;
        } on BdDecodingException {
          // A 2xx with a body this version doesn't read: BusinessDash has it.
          await remove(item.id);
          sent++;
        } catch (error) {
          if (isWorthRetrying(error)) {
            return BdSendResult(sent: sent, refused: refused, waiting: true);
          }
          await _db.customStatement(
              'UPDATE queued_submissions SET refusal = ? WHERE id = ?',
              ['$error', item.id]);
          refused++;
        }
      }
      return BdSendResult(sent: sent, refused: refused);
    } finally {
      _sending = false;
    }
  }

  // ── Signing out ───────────────────────────────────────────────────────

  /// Forgets everything kept for [owner]: their saved records and anything
  /// they queued that BusinessDash doesn't have yet.
  Future<void> forget(String owner) => _db.transaction(() async {
        await _db.customStatement(
            'DELETE FROM stored_records WHERE owner = ?', [owner]);
        await _db.customStatement(
            'DELETE FROM queued_submissions WHERE owner = ?', [owner]);
      });

  Future<void> close() => _db.close();

  // ── Errors ────────────────────────────────────────────────────────────

  /// The request never reached BusinessDash (no network, airplane mode, a
  /// timeout): read the saved copy instead.
  static bool isUnreachable(Object error) =>
      error is BdTransportException || error is TimeoutException;

  /// Worth sending again later: BusinessDash couldn't be reached, was busy,
  /// or the plan needs attention. Anything else is a refusal.
  static bool isWorthRetrying(Object error) => switch (error) {
        BdHttpException(:final status) =>
          status == 408 || status == 429 || status >= 500,
        BdAccessRejectedException() => true,
        _ => isUnreachable(error),
      };

  static Map<String, dynamic>? _decode(String json) {
    try {
      final value = jsonDecode(json);
      return value is Map<String, dynamic> ? value : null;
    } on FormatException {
      return null;
    }
  }

  /// A random (version 4) UUID, sent as the Idempotency-Key.
  static String _uuid() {
    final random = Random.secure();
    final bytes = List<int>.generate(16, (_) => random.nextInt(256));
    bytes[6] = (bytes[6] & 0x0f) | 0x40;
    bytes[8] = (bytes[8] & 0x3f) | 0x80;
    final hex = bytes.map((b) => b.toRadixString(16).padLeft(2, '0')).join();
    return '${hex.substring(0, 8)}-${hex.substring(8, 12)}-${hex.substring(12, 16)}-'
        '${hex.substring(16, 20)}-${hex.substring(20)}';
  }
}

/// What one [BdDeviceStore.send] did.
class BdSendResult {
  const BdSendResult({this.sent = 0, this.refused = 0, this.waiting = false});

  final int sent;
  final int refused;

  /// Some are still waiting: BusinessDash couldn't be reached.
  final bool waiting;
}

/// A submission waiting on this device. [id] is also its Idempotency-Key.
class BdQueuedItem {
  BdQueuedItem._(QueryRow row)
      : id = row.read<String>('id'),
        form = row.read<String>('form'),
        data = _fields(row.read<String>('data')),
        queuedAt = DateTime.fromMillisecondsSinceEpoch(row.read<int>('queued_at')),
        refusal = row.readNullable<String>('refusal');

  final String id;
  final String form;
  final Map<String, String> data;
  final DateTime queuedAt;

  /// Why BusinessDash refused it; null while it's waiting to be sent.
  final String? refusal;

  static Map<String, String> _fields(String json) {
    final value = BdDeviceStore._decode(json) ?? const {};
    return {for (final entry in value.entries) entry.key: '${entry.value}'};
  }
}

/// Whether the device has a network now; a new value on every change.
Stream<bool> networkAvailable() async* {
  final connectivity = Connectivity();
  bool online(List<ConnectivityResult> results) =>
      results.any((result) => result != ConnectivityResult.none);
  yield online(await connectivity.checkConnectivity());
  yield* connectivity.onConnectivityChanged.map(online).distinct();
}

/// Two tables, written by hand rather than generated: the store only keeps
/// JSON, so it needs no generated row classes (and no build_runner).
class _DeviceStoreDatabase extends GeneratedDatabase {
  _DeviceStoreDatabase(super.executor);

  @override
  int get schemaVersion => 1;

  @override
  Iterable<TableInfo<Table, dynamic>> get allTables => const [];

  @override
  MigrationStrategy get migration => MigrationStrategy(
        onCreate: (m) async {
          await customStatement('''
            CREATE TABLE stored_records (
              owner TEXT NOT NULL,
              object TEXT NOT NULL,
              record_id TEXT NOT NULL,
              position INTEGER NOT NULL,
              json TEXT NOT NULL,
              PRIMARY KEY (owner, object, record_id)
            )''');
          await customStatement('''
            CREATE TABLE queued_submissions (
              id TEXT NOT NULL PRIMARY KEY,
              owner TEXT NOT NULL,
              form TEXT NOT NULL,
              data TEXT NOT NULL,
              queued_at INTEGER NOT NULL,
              attempts INTEGER NOT NULL DEFAULT 0,
              refusal TEXT
            )''');
          await customStatement(
              'CREATE INDEX queued_submissions_owner ON queued_submissions (owner)');
        },
      );
}

// [bd:devicestore]
import 'dart:async';

// [/bd:devicestore]
import 'package:businessdash_sdk/businessdash_sdk.dart';
// ignore: deprecated_member_use
import 'package:flutter/material.dart';

// [bd:devicestore]
import '../device_store/device_store.dart';
// [/bd:devicestore]
import 'app_state.dart';
import 'bd_scope.dart';
import 'layout.dart';
import 'shop_parts.dart';

/// The `todos` table's universalIdentifier (`TODOS_OBJECT_ID` in
/// bd.data-model.config.ts). It's made from the table's name, so it's the
/// same in every workspace.
const todosObject = '9c850fdb-31c5-52a7-a796-b23ffc242b1f';

/// The table's generated create form. Set it Live in the dashboard.
const todoForm = 'todo-form';

class Todo {
  const Todo(
      {required this.id,
      required this.title,
      required this.done,
      this.queued = false,
      this.refusal});

  final String id;
  final String title;
  final bool done;

  /// Added on this device; BusinessDash doesn't have it yet.
  final bool queued;

  /// Why BusinessDash refused it, when it did.
  final String? refusal;
}

/// The signed-in customer's own todos: the `todos` table in your custom
/// database (bd.data-model.config.ts). Row-level security gives each customer
/// only the todos they added, so every read and submission carries their
/// session. Opened from the Account tab.
class TodosPage extends StatefulWidget {
  const TodosPage({super.key});

  @override
  State<TodosPage> createState() => _TodosPageState();
}

class _TodosPageState extends State<TodosPage> {
  final _draft = TextEditingController();
  List<Todo>? _todos;
  String? _problem;
  bool _adding = false;
  // [bd:devicestore]
  /// The list on screen is the copy saved on this device: BusinessDash
  /// couldn't be reached.
  bool _showingSavedCopy = false;
  StreamSubscription<bool>? _network;
  // [/bd:devicestore]

  @override
  void initState() {
    super.initState();
    // [bd:devicestore]
    // Send what's waiting as soon as there's a network.
    _network = networkAvailable().listen((online) {
      if (online) _refresh();
    });
    // [/bd:devicestore]
    WidgetsBinding.instance.addPostFrameCallback((_) => _refresh());
  }

  @override
  void dispose() {
    // [bd:devicestore]
    _network?.cancel();
    // [/bd:devicestore]
    _draft.dispose();
    super.dispose();
  }

  BdClient? get _client => BdScope.of(context).client;
  AppState get _app => AppScope.read(context);

  /// Sends anything waiting, then reads the list.
  Future<void> _refresh() async {
    // [bd:devicestore]
    await _sendQueued();
    // [/bd:devicestore]
    await _load();
  }

  Future<void> _load() async {
    final client = _client;
    final token = _app.sessionToken;
    if (client == null || token == null) return;
    try {
      final records = await client.records(todosObject, sessionToken: token);
      // [bd:devicestore]
      final owner = _app.userId;
      if (owner != null) {
        await _app.deviceStore?.replaceRecords(records, todosObject, owner);
      }
      _showingSavedCopy = false;
      // [/bd:devicestore]
      final todos = await _fromRecords(records);
      if (mounted) {
        setState(() {
          _todos = todos;
          _problem = null;
        });
      }
    } on BdException catch (error) {
      // [bd:devicestore]
      final store = _app.deviceStore;
      final owner = _app.userId;
      if (store != null && owner != null && BdDeviceStore.isUnreachable(error)) {
        final todos =
            await _fromRecords(await store.records(todosObject, owner));
        if (mounted) {
          setState(() {
            _todos = todos;
            _showingSavedCopy = true;
          });
        }
        return;
      }
      // [/bd:devicestore]
      if (mounted) {
        setState(() => _problem = "Your todos couldn't be loaded. Pull to try again.");
      }
    }
  }

  Future<void> _add() async {
    final title = _draft.text.trim();
    final client = _client;
    final token = _app.sessionToken;
    if (title.isEmpty || client == null || token == null) return;
    final data = {'title': title};
    setState(() => _problem = null);
    // [bd:devicestore]
    // Saved on the device first, so a dropped connection can't lose it, then
    // sent with its queue id as the Idempotency-Key.
    final store = _app.deviceStore;
    final owner = _app.userId;
    if (store != null && owner != null) {
      await store.enqueue(todoForm, data, owner);
      _draft.clear();
      await _refresh();
      return;
    }
    // [/bd:devicestore]
    setState(() => _adding = true);
    try {
      await client.submitForm(todoForm, data: data, sessionToken: token);
      _draft.clear();
      await _load();
    } on BdException catch (error) {
      if (mounted) {
        setState(() => _problem =
            bdProblem(error, "Your todo couldn't be added. Try again."));
      }
    } finally {
      if (mounted) setState(() => _adding = false);
    }
  }

  Future<List<Todo>> _fromRecords(List<DataModelRecord> records) async {
    final stored = [
      for (final record in records)
        Todo(
            id: record.id,
            title: record.string('title') ?? 'Untitled',
            done: record.boolean('done') ?? false),
    ];
    // [bd:devicestore]
    // Then what was added on this device and isn't there yet.
    final store = _app.deviceStore;
    final owner = _app.userId;
    if (store != null && owner != null) {
      return [
        ...stored,
        for (final item in await store.queued(owner, form: todoForm))
          Todo(
              id: item.id,
              title: item.data['title'] ?? 'Untitled',
              done: false,
              queued: true,
              refusal: item.refusal),
      ];
    }
    // [/bd:devicestore]
    return stored;
  }
  // [bd:devicestore]

  /// Sends the todos added on this device that BusinessDash doesn't have yet.
  Future<void> _sendQueued() async {
    final client = _client;
    final token = _app.sessionToken;
    final owner = _app.userId;
    final store = _app.deviceStore;
    if (client == null || token == null || owner == null || store == null) {
      return;
    }
    await store.send(
        owner,
        (form, data, key) => client.submitForm(form,
            data: data, sessionToken: token, idempotencyKey: key));
  }

  Future<void> _discard(Todo todo) async {
    await _app.deviceStore?.remove(todo.id);
    await _load();
  }

  Future<void> _retry(Todo todo) async {
    await _app.deviceStore?.retry(todo.id);
    await _refresh();
  }
  // [/bd:devicestore]

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final todos = _todos;
    return Scaffold(
      appBar: AppBar(title: const Text('My todos')),
      body: RefreshIndicator(
        onRefresh: _refresh,
        child: ListView(
          padding: pageInsets(context, EdgeInsets.zero),
          children: [
            // [bd:devicestore]
            if (_showingSavedCopy)
              const ListTile(
                leading: Icon(Icons.wifi_off),
                title: Text(
                    "You're offline. These are the todos saved on this device; new ones are sent when you're back online."),
              ),
            // [/bd:devicestore]
            Padding(
              padding: const EdgeInsets.all(16),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                spacing: 8,
                children: [
                  Row(
                    spacing: 8,
                    children: [
                      Expanded(
                        child: TextField(
                          controller: _draft,
                          decoration:
                              const InputDecoration(labelText: 'Add a todo'),
                          onSubmitted: (_) => _add(),
                        ),
                      ),
                      FilledButton(
                          onPressed: _adding ? null : _add,
                          child: const Text('Add')),
                    ],
                  ),
                  if (_problem case final problem?)
                    Text(problem,
                        style: TextStyle(color: theme.colorScheme.error)),
                  Text(
                    'Only you see your todos. Your team sees them all in the dashboard.',
                    style: theme.textTheme.bodySmall,
                  ),
                ],
              ),
            ),
            if (todos == null && _problem == null)
              const Padding(
                  padding: EdgeInsets.all(24),
                  child: Center(child: CircularProgressIndicator()))
            else if (todos != null && todos.isEmpty)
              const Padding(
                padding: EdgeInsets.all(24),
                child: Text('Nothing yet. Add your first todo above.',
                    textAlign: TextAlign.center),
              ),
            for (final todo in todos ?? const <Todo>[])
              ListTile(
                title: Text(todo.title,
                    style: todo.done
                        ? const TextStyle(
                            decoration: TextDecoration.lineThrough)
                        : null),
                // [bd:devicestore]
                subtitle: !todo.queued
                    ? null
                    : Wrap(
                        crossAxisAlignment: WrapCrossAlignment.center,
                        children: [
                          if (todo.refusal case final refusal?)
                            Text(refusal,
                                style:
                                    TextStyle(color: theme.colorScheme.error))
                          else
                            const Text('Waiting to send'),
                          if (todo.refusal != null)
                            TextButton(
                                onPressed: () => _retry(todo),
                                child: const Text('Try again')),
                          TextButton(
                              onPressed: () => _discard(todo),
                              child: const Text('Remove')),
                        ],
                      ),
                // [/bd:devicestore]
              ),
          ],
        ),
      ),
    );
  }
}

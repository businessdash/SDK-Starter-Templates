import 'dart:async';

// ignore: deprecated_member_use
import 'package:flutter/material.dart';

import 'package:businessdash_sdk/businessdash_sdk.dart';
import 'bd_scope.dart';
import 'layout.dart';

/// Front Desk chat.
///
/// The BD chat API is polling-only — there is no SSE or WebSocket anywhere
/// in the Package API. `ChatFeed` wraps that loop in a `Stream`, so this
/// widget owns no `Timer`: listening starts the poll and disposing cancels
/// it, which stops the network work through the stream's `onCancel`.
class ChatPage extends StatefulWidget {
  const ChatPage({super.key});

  @override
  State<ChatPage> createState() => _ChatPageState();
}

class _ChatPageState extends State<ChatPage> {
  final _messages = <ChatMessage>[];
  final _controller = TextEditingController();
  final _scroll = ScrollController();
  BdClient? _client;
  ChatFeed? _feed;
  StreamSubscription<List<ChatMessage>>? _polling;
  bool _failed = false;
  bool _sending = false;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    final scope = BdScope.of(context);
    if (_client != null || scope.client == null) return;
    _client = scope.client;
    unawaited(_open(scope.client!, scope.visitorToken));
  }

  /// Picks up this install's conversation, or starts one. A visitor token is
  /// not a session id: the platform answers with the one to read and send with.
  Future<void> _open(BdClient client, String visitorToken) async {
    setState(() => _failed = false);
    try {
      final feed = await ChatFeed.start(client, visitorToken: visitorToken);
      if (!mounted) return;
      setState(() => _feed = feed);
      _polling = feed
          .messages()
          .listen((batch) => setState(() => _messages.addAll(batch)));
    } catch (_) {
      if (mounted) setState(() => _failed = true);
    }
  }

  @override
  void dispose() {
    _polling?.cancel();
    _controller.dispose();
    _scroll.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Front desk')),
      body: Column(
        children: [
          Expanded(child: _conversation(context)),
          const Divider(height: 1),
          Padding(
            padding: pageInsets(context, const EdgeInsets.all(8)),
            child: Row(
              children: [
                Expanded(
                  child: TextField(
                    controller: _controller,
                    decoration: const InputDecoration(
                      hintText: 'Ask us anything…',
                    ),
                    onSubmitted: (_) => _send(),
                  ),
                ),
                IconButton(
                    tooltip: 'Send',
                    icon: const Icon(Icons.send),
                    onPressed: _feed == null || _sending ? null : _send),
              ],
            ),
          ),
        ],
      ),
    );
  }

  Widget _conversation(BuildContext context) {
    if (_failed) {
      return Center(
        child: Column(mainAxisSize: MainAxisSize.min, children: [
          const Text("We couldn't open the chat."),
          TextButton(
            onPressed: () => _open(_client!, BdScope.of(context).visitorToken),
            child: const Text('Try again'),
          ),
        ]),
      );
    }
    if (_messages.isEmpty) return const Center(child: Text('Say hello.'));

    // Drawn from the bottom up, so the newest message is the one in view: when
    // the chat opens, when a message arrives, and when the keyboard does.
    return ListView.builder(
      controller: _scroll,
      reverse: true,
      padding: pageInsets(context, EdgeInsets.zero),
      itemCount: _messages.length,
      itemBuilder: (context, index) {
        final message = _messages[_messages.length - 1 - index];
        return ListTile(
          title: Text(message.content),
          subtitle: Text(message.role),
        );
      },
    );
  }

  Future<void> _send() async {
    final text = _controller.text.trim();
    final feed = _feed;
    if (text.isEmpty || feed == null || _sending) return;

    setState(() => _sending = true);
    try {
      // The next poll picks up the echo, so nothing is merged locally.
      await feed.send(text);
      if (!mounted) return;
      _controller.clear();
      if (_scroll.hasClients) _scroll.jumpTo(0);
    } catch (_) {
      // What they typed stays in the box.
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(content: Text("That didn't send. Please try again.")));
    } finally {
      if (mounted) setState(() => _sending = false);
    }
  }
}

import 'client.dart';
import 'errors.dart';

/// Why something for paying customers stays closed, and the words to say so.
enum PaywallBlock {
  /// Nobody is signed in.
  signIn('Sign in to see this',
      'This is for customers with a plan. Sign in to check yours.', 'Sign in'),

  /// Signed in, without it.
  upgrade(
      'This is part of a paid plan', 'Choose a plan to open it.', 'See plans'),

  /// BD couldn't say, so it stays closed.
  unavailable("We couldn't check your plan", 'Please try again in a minute.',
      'Try again');

  const PaywallBlock(this.title, this.body, this.action);

  final String title;
  final String body;
  final String action;
}

/// What BD said: allowed, or why not.
class PaywallAccess {
  const PaywallAccess.allowed() : blocked = null;
  const PaywallAccess.blocked(PaywallBlock this.blocked);

  /// Null when they're allowed.
  final PaywallBlock? blocked;
  bool get allowed => blocked == null;

  @override
  bool operator ==(Object other) =>
      other is PaywallAccess && other.blocked == blocked;

  @override
  int get hashCode => blocked.hashCode;

  @override
  String toString() => 'PaywallAccess(${blocked?.name ?? 'allowed'})';
}

extension BdPaywall on BdClient {
  /// Whether the customer has what [name] asks for: a plan's key or id, or an
  /// unlock's name. Null asks for any plan.
  ///
  /// ```dart
  /// final access = await bd.paywall('pro', session);
  /// ```
  ///
  /// It decides what to draw and nothing more. The app is in the customer's
  /// hands, so load anything private from a server that checks too.
  Future<PaywallAccess> paywall(String? name, String? session,
      {String? organizationId}) async {
    if (session == null || session.trim().isEmpty) {
      return const PaywallAccess.blocked(PaywallBlock.signIn);
    }
    try {
      final answer = await get('customer-portal/paywall', query: {
        'name': name,
      }, headers: {
        'X-BD-Session-Token': session,
        if (organizationId != null) 'X-BD-Customer-Portal-Org': organizationId,
      });
      // Only a real true opens it: "true" in quotes, 1 or nothing doesn't.
      return switch (answer['allowed']) {
        true => const PaywallAccess.allowed(),
        false => const PaywallAccess.blocked(PaywallBlock.upgrade),
        _ => const PaywallAccess.blocked(PaywallBlock.unavailable),
      };
    } on BdHttpException catch (error) {
      return PaywallAccess.blocked(
          error.status == 401 ? PaywallBlock.signIn : PaywallBlock.unavailable);
    } catch (_) {
      return const PaywallAccess.blocked(PaywallBlock.unavailable);
    }
  }
}

/// The app's one memory of what the paywall answered, shared by everything on
/// screen that asks.
///
/// A yes is kept five minutes and a no never is, so a customer who has just
/// paid gets in without signing out.
class PaywallStore {
  PaywallStore(this._load,
      {void Function()? onChange, DateTime Function()? now})
      : _onChange = onChange,
        _now = now ?? DateTime.now;

  /// How long a yes is kept.
  static const keep = Duration(minutes: 5);

  final Future<PaywallAccess> Function(String? name) _load;
  final void Function()? _onChange;
  final DateTime Function() _now;

  final _answers = <String?, PaywallAccess>{};
  final _allowedAt = <String?, DateTime>{};
  final _asking = <String?, Future<PaywallAccess>>{};

  // An answer asked for before `clear()` is the last customer's.
  var _customer = 0;

  /// The last answer about [name], or null before the first.
  PaywallAccess? operator [](String? name) => _answers[name];

  bool _isKept(String? name) {
    final at = _allowedAt[name];
    if (at == null) return false;
    final age = _now().difference(at);
    // A clock that was turned back doesn't keep a yes for longer.
    return !age.isNegative && age < keep;
  }

  /// Ask, unless there's a yes from the last five minutes.
  Future<PaywallAccess> check(String? name) => _isKept(name)
      ? Future.value(const PaywallAccess.allowed())
      : _asking[name] ??= _ask(name);

  Future<PaywallAccess> _ask(String? name) async {
    final mine = _customer;
    const unavailable = PaywallAccess.blocked(PaywallBlock.unavailable);
    PaywallAccess access;
    try {
      access = await _load(name);
    } catch (_) {
      access = unavailable;
    }
    if (mine != _customer) return unavailable;
    _asking.remove(name);
    final before = _answers[name];
    // A dropped connection doesn't take away what's already on screen.
    if (before != null && before.allowed && access == unavailable) {
      return before;
    }
    if (access.allowed) {
      _allowedAt[name] = _now();
    } else {
      _allowedAt.remove(name);
    }
    _answers[name] = access;
    if (access != before) _onChange?.call();
    return access;
  }

  /// Ask again about whatever isn't a recent yes: when the app comes back, or
  /// a payment went through.
  void recheck() {
    for (final name in _answers.keys.toList()) {
      if (!_isKept(name)) check(name);
    }
  }

  /// Forget everything: on signing in or out.
  void clear() {
    _customer++;
    _answers.clear();
    _allowedAt.clear();
    _asking.clear();
  }
}

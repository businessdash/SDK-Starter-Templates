import 'client.dart';
import 'errors.dart';

/// What a person can join a program as, such as tester or reviewer.
class AccessRole {
  const AccessRole({required this.key, required this.label});

  factory AccessRole.fromJson(Map<String, dynamic> json) =>
      AccessRole(key: '${json['key']}', label: '${json['label']}');

  final String key;
  final String label;
}

/// A beta, early access list or waitlist the business runs from its
/// dashboard.
class AccessProgram {
  const AccessProgram({
    required this.key,
    required this.kind,
    required this.name,
    required this.isOpen,
    this.description,
    this.roles = const [],
  });

  factory AccessProgram.fromJson(Map<String, dynamic> json) => AccessProgram(
        key: '${json['key']}',
        kind: '${json['kind']}',
        name: '${json['name']}',
        description: json['description'] as String?,
        isOpen: json['isOpen'] == true,
        roles: [
          for (final role in json['roles'] as List? ?? const [])
            if (role is Map<String, dynamic>) AccessRole.fromJson(role),
        ],
      );

  final String key;

  /// `beta`, `early_access` or `waitlist`.
  final String kind;
  final String name;
  final String? description;

  /// Taking new requests. A closed program still answers who's in.
  final bool isOpen;
  final List<AccessRole> roles;
}

/// Where the signed-in customer stands in a program.
class AccessStanding {
  const AccessStanding({
    required this.status,
    this.role,
    this.appliedAt,
    this.links = const {},
  });

  factory AccessStanding.fromJson(Map<String, dynamic> json) => AccessStanding(
        status: '${json['status']}',
        role: json['role'] as String?,
        appliedAt: json['appliedAt'] as String?,
        links: {
          for (final MapEntry(:key, :value)
              in (json['links'] as Map<String, dynamic>? ?? const {}).entries)
            if (value is String && Uri.tryParse(value) != null)
              key: Uri.parse(value),
        },
      );

  /// `none` until they apply, then `pending`, `approved` or `declined`.
  final String status;
  final String? role;
  final String? appliedAt;

  /// Where to go once they're approved: `testflight`, `googlePlay`,
  /// `googleGroup` (a free Google group to join before `googlePlay`), `web`,
  /// `discord`. Empty until then.
  final Map<String, Uri> links;

  bool get isApproved => status == 'approved';
}

class AccessAnswer {
  const AccessAnswer({required this.program, this.standing});

  factory AccessAnswer.fromJson(Map<String, dynamic> json) => AccessAnswer(
        program:
            AccessProgram.fromJson(json['program'] as Map<String, dynamic>),
        standing: switch (json['standing']) {
          final Map<String, dynamic> standing =>
            AccessStanding.fromJson(standing),
          _ => null,
        },
      );

  final AccessProgram program;

  /// Null when nobody is signed in.
  final AccessStanding? standing;

  /// Signed in, taking requests, and not already asked or in.
  bool get canApply => program.isOpen && standing?.status == 'none';
}

/// Beta sign-up: read a program, and ask to join it.
///
/// ```dart
/// final answer = await client.accessProgram('my-beta', sessionToken: token);
/// if (answer.canApply) {
///   await client.applyForAccess('my-beta', sessionToken: token, role: 'tester');
/// }
/// ```
extension BdAccess on BdClient {
  /// The program and where the customer stands. Works signed out, and a
  /// session that has expired reads as signed out.
  Future<AccessAnswer> accessProgram(String program,
      {String? sessionToken}) async {
    final path = 'auth/access/${Uri.encodeComponent(program)}';
    if (sessionToken != null && sessionToken.isNotEmpty) {
      try {
        return AccessAnswer.fromJson(
            await get(path, headers: {'x-bd-session': sessionToken}));
      } on BdHttpException catch (error) {
        if (error.status != 401) rethrow;
      }
    }
    return AccessAnswer.fromJson(await get(path));
  }

  /// Ask to join. It needs the customer's session, so show the sign-in screen
  /// (`BdSignIn`) first. Asking twice is harmless: it answers with the first
  /// request.
  ///
  /// [role] is a role's key, the program's first when null; [note] is what
  /// they want to tell the business; [source] says where they asked, such as
  /// `ios` or `android`. Throws [BdHttpException] with status 401 when the
  /// session has expired.
  Future<AccessAnswer> applyForAccess(
    String program, {
    required String sessionToken,
    String? role,
    String? note,
    String? source,
    String? device,
    String? locale,
  }) async =>
      AccessAnswer.fromJson(await post(
        'auth/access/${Uri.encodeComponent(program)}',
        headers: {'x-bd-session': sessionToken},
        body: {
          if (role != null) 'role': role,
          if (note != null) 'note': note,
          if (source != null) 'source': source,
          if (device != null) 'device': device,
          if (locale != null) 'locale': locale,
        },
      ));
}

import 'reviews.dart';

/// The words the Account screen shows, and how a job and a plan read. The
/// same rules and words as every BD starter's account page.
class AccountText {
  const AccountText._();

  static const intro = 'Your jobs, quotes, and invoices live here.';
  static const unlinked =
      "We couldn't find any jobs linked to your account yet. Once we've started work for you, it'll show up here.";
  static const noJobs = "You don't have any jobs yet.";
  static const jobsFailed =
      "We couldn't load your jobs just now. Please try again in a minute.";
  static const noPlan = "You don't have a plan yet.";
  static const planFailed = "We couldn't change your plan. Please try again.";
  static const reviewSent =
      "Thanks! Your review was submitted and will appear once it's approved.";

  /// "Welcome back, Ada.", or what the screen is for when BD has no name.
  static String greeting(String? firstName) {
    final name = firstName?.trim() ?? '';
    return name.isEmpty ? intro : 'Welcome back, $name.';
  }

  /// "Sep 3, 2026" (in UTC), or null without a date.
  static String? date(String? iso) {
    final text = Reviews.date(iso);
    return text.isEmpty ? null : text;
  }

  /// "in_progress" reads "In Progress".
  static String status(String? status) => (status ?? '')
      .split(RegExp(r'[_\-\s]+'))
      .where((word) => word.isNotEmpty)
      .map((word) => word[0].toUpperCase() + word.substring(1))
      .join(' ');
}

/// One of the customer's jobs.
class CustomerJob {
  const CustomerJob(
      {required this.id,
      this.name,
      this.status,
      this.startDate,
      this.dueDate,
      this.statusCompletedAt});

  factory CustomerJob.fromJson(Map<String, dynamic> json) => CustomerJob(
        id: _text(json['id']) ?? '',
        name: _text(json['name']),
        status: _text(json['status']),
        startDate: _text(json['startDate']),
        dueDate: _text(json['dueDate']),
        statusCompletedAt: _text(json['statusCompletedAt']),
      );

  final String id;
  final String? name;
  final String? status;
  final String? startDate;
  final String? dueDate;
  final String? statusCompletedAt;

  /// Done jobs have the day they were completed.
  bool get isPast => statusCompletedAt != null;

  String get title {
    final text = name?.trim() ?? '';
    return text.isEmpty ? 'Service job' : text;
  }

  String get badge => isPast ? 'Completed' : 'In progress';

  /// "Scheduled · Started Sep 3, 2026 · Due Sep 10, 2026".
  String get details {
    final done = AccountText.date(statusCompletedAt);
    final started = AccountText.date(startDate);
    final due = isPast ? null : AccountText.date(dueDate);
    return [
      AccountText.status(status),
      if (done != null)
        'Completed $done'
      else if (started != null)
        'Started $started',
      if (due != null) 'Due $due',
    ].where((part) => part.isNotEmpty).join(' · ');
  }
}

/// The jobs in the portal's work feed (`PortalResource.work`).
class CustomerWork {
  const CustomerWork({required this.unlinked, required this.jobs});

  factory CustomerWork.fromJson(Map<String, dynamic> json) {
    final jobs = json['jobs'];
    return CustomerWork(
      unlinked: json['unlinked'] == true,
      jobs: [
        if (jobs is List)
          for (final job in jobs.whereType<Map<String, dynamic>>())
            CustomerJob.fromJson(job),
      ],
    );
  }

  /// The sign-in's email matches no customer of this business yet.
  final bool unlinked;
  final List<CustomerJob> jobs;

  List<CustomerJob> get currentJobs =>
      jobs.where((job) => !job.isPast).toList();
  List<CustomerJob> get pastJobs => jobs.where((job) => job.isPast).toList();
}

/// What the customer last did to their plan. It wins over the stored status,
/// which lags until the payment provider confirms.
enum PlanChange { cancelled, resumed }

/// The customer's plan, ready to show.
class PlanSummary {
  const PlanSummary(
      {required this.name,
      required this.cancelPending,
      required this.note,
      required this.canChange});

  final String name;
  final bool cancelPending;

  /// What happens next: "Renews Sep 3, 2026."
  final String note;

  /// False for a plan bought for good: there's nothing to cancel.
  final bool canChange;

  String get badge => cancelPending ? 'Cancelled' : 'Active';
  String get action => cancelPending ? 'Keep my plan' : 'Cancel plan';

  /// Whether "Your plan" has something to say: a plan they hold, plans on
  /// sale, or a change that failed. A reply that couldn't be read (null) says
  /// nothing: "You don't have a plan yet." could be untrue.
  static bool isShown(Map<String, dynamic>? reply, {String? problem}) {
    final offerings = reply?['offerings'];
    return from(reply) != null ||
        (offerings is List && offerings.isNotEmpty) ||
        problem != null;
  }

  /// From `PortalResource.subscription`; null without a plan they have access
  /// to. `hasAccess` decides, never `status`: a cancelled plan keeps its
  /// access until the paid period ends.
  static PlanSummary? from(Map<String, dynamic>? reply, {PlanChange? change}) {
    final subscription = reply?['subscription'];
    if (subscription is! Map || subscription['hasAccess'] != true) return null;
    final plan = subscription['plan'];
    final name = (plan is Map ? _text(plan['name']) : null) ?? 'Subscription';
    if (subscription['type'] == 'lifetime') {
      return PlanSummary(
          name: name,
          cancelPending: false,
          note: 'Yours for good. Nothing renews.',
          canChange: false);
    }
    final pending = change != null
        ? change == PlanChange.cancelled
        : subscription['cancelledButActive'] == true;
    final until = AccountText.date(_text(subscription['expiresAt']));
    return PlanSummary(
      name: name,
      cancelPending: pending,
      note: pending
          ? "It won't renew. You keep everything${until == null ? '' : ' until $until'}."
          : until == null
              ? 'Renews automatically.'
              : 'Renews $until.',
      canChange: true,
    );
  }
}

String? _text(Object? value) =>
    value is String && value.isNotEmpty ? value : null;

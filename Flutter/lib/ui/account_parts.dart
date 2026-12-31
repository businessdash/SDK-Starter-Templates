import 'package:businessdash_sdk/businessdash_sdk.dart';
// ignore: deprecated_member_use
import 'package:flutter/material.dart';

import 'app_state.dart';
import 'review_parts.dart';

// The Account screen's parts. AccountPage lays them out; the sections and
// cards take plain values, so you can move, restyle, drop or replace any of
// them. The rules and the words are account.dart in businessdash_sdk.

/// The signed-in customer's plan, then their current and past jobs.
class AccountDashboard extends StatefulWidget {
  const AccountDashboard({super.key, required this.client});

  final BdClient client;

  @override
  State<AccountDashboard> createState() => _AccountDashboardState();
}

class _AccountDashboardState extends State<AccountDashboard> {
  CustomerWork? _work;
  bool _workFailed = false;
  Map<String, dynamic>? _subscription;
  bool _changing = false;
  String? _planProblem;
  String? _token;
  int _plansBought = 0;

  PortalResource? _portal(AppState app) {
    final token = app.sessionToken;
    return token == null
        ? null
        : widget.client.portal(token, organizationId: app.organizationId);
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    final app = AppScope.of(context);
    if (app.sessionToken == _token) {
      // They bought a plan on the Plans page, which opens over this one.
      if (app.plansBought != _plansBought) {
        _plansBought = app.plansBought;
        if (_portal(app) case final portal?) _loadPlan(portal);
      }
      return;
    }
    _token = app.sessionToken;
    _plansBought = app.plansBought;
    // Someone else's account starts empty.
    _work = null;
    _workFailed = false;
    _subscription = null;
    _planProblem = null;
    final portal = _portal(app);
    if (portal == null) return;
    _loadWork(portal);
    _loadPlan(portal);
  }

  Future<void> _loadWork(PortalResource portal) async {
    CustomerWork? work;
    try {
      work = CustomerWork.fromJson(await portal.work());
    } on Exception {
      work = null;
    }
    if (!mounted || portal.sessionToken != _token) return;
    setState(() {
      _work = work;
      _workFailed = work == null;
    });
  }

  Future<void> _loadPlan(PortalResource portal) async {
    Map<String, dynamic>? subscription;
    try {
      subscription = await portal.subscription();
    } on Exception {
      subscription = null;
    }
    if (!mounted || portal.sessionToken != _token) return;
    setState(() => _subscription = subscription);
  }

  /// Cancels at the end of the paid period, or takes a pending cancel back.
  Future<void> _changePlan(PlanSummary plan) async {
    final app = AppScope.read(context);
    final portal = _portal(app);
    if (portal == null) return;
    setState(() {
      _changing = true;
      _planProblem = null;
    });
    String? problem;
    try {
      plan.cancelPending
          ? await portal.resumeSubscription()
          : await portal.cancelSubscription();
      if (app.sessionToken == portal.sessionToken) {
        app.planChange =
            plan.cancelPending ? PlanChange.resumed : PlanChange.cancelled;
      }
    } on Exception {
      problem = AccountText.planFailed;
    }
    if (!mounted) return;
    setState(() {
      _changing = false;
      if (portal.sessionToken == _token) _planProblem = problem;
    });
  }

  @override
  Widget build(BuildContext context) {
    final plan = PlanSummary.from(_subscription,
        change: AppScope.of(context).planChange);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: 24,
      children: [
        // Not while it loads, nor with no plan and none on sale.
        if (PlanSummary.isShown(_subscription, problem: _planProblem))
          PlanSection(
            plan: plan,
            changing: _changing,
            problem: _planProblem,
            onChange: plan == null ? null : () => _changePlan(plan),
          ),
        JobsSection(work: _work, failed: _workFailed),
      ],
    );
  }
}

/// The customer's plan, with Cancel, or Keep my plan while a cancel is
/// pending.
class PlanSection extends StatelessWidget {
  const PlanSection(
      {super.key,
      required this.plan,
      this.changing = false,
      this.problem,
      this.onChange});

  final PlanSummary? plan;
  final bool changing;
  final String? problem;
  final VoidCallback? onChange;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final plan = this.plan;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: 8,
      children: [
        Text('Your plan', style: theme.textTheme.titleMedium),
        Card.outlined(
          margin: EdgeInsets.zero,
          child: Padding(
            padding: const EdgeInsets.all(16),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              spacing: 8,
              children: [
                if (plan != null) ...[
                  _TitleAndBadge(plan.name, plan.badge,
                      active: !plan.cancelPending),
                  Text(plan.note, style: theme.textTheme.bodyMedium),
                  if (plan.canChange)
                    OutlinedButton(
                        onPressed: changing ? null : onChange,
                        child: Text(plan.action)),
                ] else
                  const Text(AccountText.noPlan),
                if (problem != null)
                  Text(problem!,
                      style: TextStyle(color: theme.colorScheme.error)),
              ],
            ),
          ),
        ),
      ],
    );
  }
}

/// Current jobs, then past ones; or why there are none to show.
class JobsSection extends StatelessWidget {
  const JobsSection({super.key, required this.work, this.failed = false});

  /// Null while loading.
  final CustomerWork? work;
  final bool failed;

  @override
  Widget build(BuildContext context) {
    final work = this.work;
    if (failed) return const Text(AccountText.jobsFailed);
    if (work == null) return const Center(child: CircularProgressIndicator());
    if (work.unlinked) return const Text(AccountText.unlinked);
    if (work.jobs.isEmpty) return const Text(AccountText.noJobs);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      spacing: 8,
      children: [
        for (final (title, jobs) in [
          ('Current jobs', work.currentJobs),
          ('Past jobs', work.pastJobs),
        ])
          if (jobs.isNotEmpty) ...[
            Text(title, style: Theme.of(context).textTheme.titleMedium),
            for (final job in jobs) JobCard(key: ValueKey(job.id), job: job),
          ],
      ],
    );
  }
}

/// One job: its name and badge, where it stands, and a way to review it.
class JobCard extends StatelessWidget {
  const JobCard({super.key, required this.job});

  final CustomerJob job;

  @override
  Widget build(BuildContext context) => Card.outlined(
        margin: EdgeInsets.zero,
        child: Padding(
          padding: const EdgeInsets.all(16),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            spacing: 8,
            children: [
              _TitleAndBadge(job.title, job.badge, active: !job.isPast),
              Text(job.details, style: Theme.of(context).textTheme.bodyMedium),
              ReviewWriter(jobId: job.id),
            ],
          ),
        ),
      );
}

class _TitleAndBadge extends StatelessWidget {
  const _TitleAndBadge(this.title, this.badge, {required this.active});

  final String title;
  final String badge;
  final bool active;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final colors = theme.colorScheme;
    return SizedBox(
      width: double.infinity,
      // A long title takes the whole line and the badge goes under it.
      child: Wrap(
        alignment: WrapAlignment.spaceBetween,
        crossAxisAlignment: WrapCrossAlignment.center,
        spacing: 8,
        runSpacing: 4,
        children: [
          Text(title, style: theme.textTheme.titleSmall),
          DecoratedBox(
            decoration: BoxDecoration(
              color: active
                  ? colors.primaryContainer
                  : colors.surfaceContainerHighest,
              borderRadius: BorderRadius.circular(999),
            ),
            child: Padding(
              padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
              child: Text(badge,
                  style: theme.textTheme.labelMedium?.copyWith(
                      color: active
                          ? colors.onPrimaryContainer
                          : colors.onSurfaceVariant)),
            ),
          ),
        ],
      ),
    );
  }
}

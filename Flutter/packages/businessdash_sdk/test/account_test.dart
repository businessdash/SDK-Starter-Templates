import 'package:businessdash_sdk/businessdash_sdk.dart';
import 'package:test/test.dart';

Map<String, dynamic> _plan(Map<String, Object?> fields) => {
      'subscription': {
        'plan': {'name': 'Gold'},
        ...fields
      },
      'offerings': <Object>[],
    };

void main() {
  test('jobs split on their completed date, and read the same as on the web',
      () {
    final work = CustomerWork.fromJson({
      'unlinked': false,
      'jobs': [
        {
          'id': 'j1',
          'name': ' ',
          'status': 'in_progress',
          'startDate': '2026-09-03T00:00:00.000Z',
          'dueDate': '2026-09-10T00:00:00.000Z',
          'statusCompletedAt': null,
        },
        {
          'id': 'j2',
          'name': 'Roof',
          'status': 'done',
          'startDate': '2026-08-01T00:00:00.000Z',
          'dueDate': '2026-08-09T00:00:00.000Z',
          'statusCompletedAt': '2026-08-07T10:00:00.000Z',
        },
      ],
    });
    final current = work.currentJobs.single;
    expect(current.title, 'Service job');
    expect(current.details,
        'In Progress · Started Sep 3, 2026 · Due Sep 10, 2026');
    expect(current.badge, 'In progress');
    final past = work.pastJobs.single;
    expect(past.details, 'Done · Completed Aug 7, 2026');
    expect(past.badge, 'Completed');
    expect(CustomerWork.fromJson({'unlinked': true}).unlinked, isTrue);
  });

  test('the greeting uses a first name when there is one', () {
    expect(AccountText.greeting('Ada'), 'Welcome back, Ada.');
    expect(AccountText.greeting(' '), AccountText.intro);
    expect(AccountText.greeting(null), AccountText.intro);
  });

  test('a plan reads from hasAccess, not status', () {
    const until = '2026-12-01T00:00:00Z';
    final active = PlanSummary.from(
        _plan({'hasAccess': true, 'status': 'cancelled', 'expiresAt': until}))!;
    expect([active.name, active.badge, active.action, active.note],
        ['Gold', 'Active', 'Cancel plan', 'Renews Dec 1, 2026.']);
    final pending = PlanSummary.from(_plan(
        {'hasAccess': true, 'cancelledButActive': true, 'expiresAt': until}))!;
    expect([
      pending.badge,
      pending.action,
      pending.note
    ], [
      'Cancelled',
      'Keep my plan',
      "It won't renew. You keep everything until Dec 1, 2026."
    ]);
    final undated = _plan({'hasAccess': true, 'expiresAt': null});
    expect(PlanSummary.from(undated)!.note, 'Renews automatically.');
    expect(PlanSummary.from(undated, change: PlanChange.cancelled)!.note,
        "It won't renew. You keep everything.");
    final lifetime =
        PlanSummary.from(_plan({'hasAccess': true, 'type': 'lifetime'}))!;
    expect(lifetime.canChange, isFalse);
    expect(lifetime.note, 'Yours for good. Nothing renews.');
    expect(PlanSummary.from(_plan({'hasAccess': false, 'status': 'active'})),
        isNull);
    expect(PlanSummary.from({'subscription': null}), isNull);
    expect(PlanSummary.from(null), isNull);
  });

  test('the plan section shows only when it has something to say', () {
    final onSale = {
      'subscription': null,
      'offerings': [
        {'id': 'p1', 'name': 'Gold'}
      ]
    };
    final nothing = {'subscription': null, 'offerings': <Object>[]};
    expect(PlanSummary.isShown(onSale), isTrue);
    expect(PlanSummary.isShown(nothing), isFalse);
    expect(PlanSummary.isShown(null), isFalse);
    expect(
        PlanSummary.isShown(nothing, problem: AccountText.planFailed), isTrue);
    expect(PlanSummary.isShown(_plan({'hasAccess': true})), isTrue);
  });

  test('what the customer just did wins over the stored status', () {
    final stale = _plan({'hasAccess': true, 'cancelledButActive': true});
    expect(
        PlanSummary.from(stale, change: PlanChange.resumed)!.badge, 'Active');
  });
}

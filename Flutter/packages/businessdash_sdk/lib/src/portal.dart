import 'client.dart';
import 'reviews.dart';

/// The customer portal, and the notification settings that hang off it.
///
/// ## Every call is scoped to a signed-in customer
///
/// [sessionToken] identifies the PERSON. Without it these routes are
/// unauthenticated, which does not error so much as return an empty portal —
/// and an empty portal reads like a bug in your own code.
///
/// ## [organizationId] chooses WHOSE data
///
/// A customer can buy from several businesses on this platform. The org id
/// says which tenant's records to read; the server still checks the customer
/// belongs to it, so this widens nothing.
///
/// It matters most for notification preferences, which are stored per
/// (org, customer): muting marketing email from one company must not mute it
/// from the others. They are separate relationships, and collapsing them into
/// one setting would either leak a decision across companies or force the
/// customer to accept the loudest of them.
///
/// Build one of these per company from [PortalResource.otherOrgs].
class PortalResource {
  const PortalResource(this._client, this.sessionToken, {this.organizationId});

  final BdClient _client;
  final String sessionToken;
  final String? organizationId;

  Map<String, String> get _headers => {
        'X-BD-Session-Token': sessionToken,
        if (organizationId != null) 'X-BD-Customer-Portal-Org': organizationId!,
      };

  /// Org branding and which portal features are on. Call before rendering.
  Future<Map<String, dynamic>> context() =>
      _client.get('customer-portal/context', headers: _headers);

  /// The work feed: jobs, quotes, invoices and orders in one bundle.
  Future<Map<String, dynamic>> work() =>
      _client.get('customer-portal/work', headers: _headers);

  Future<Map<String, dynamic>> profile() =>
      _client.get('customer-portal/profile', headers: _headers);

  /// The other companies this customer belongs to.
  ///
  /// Each returned `orgId` can build another [PortalResource] — that is how a
  /// dashboard offers per-company notification settings.
  ///
  /// A list, one entry per company. This used to be typed as a map, which the
  /// client turned into an empty one, so it always looked like no other
  /// companies.
  Future<List<Map<String, dynamic>>> otherOrgs() async {
    final decoded = await _client.sendJson(
      'GET',
      'customer-portal/other-orgs',
      headers: _headers,
    );
    return decoded is List
        ? decoded.whereType<Map<String, dynamic>>().toList()
        : const [];
  }

  Future<Map<String, dynamic>> orders({int? limit}) => _client.get(
        'customer-portal/orders',
        query: {'limit': limit?.toString()},
        headers: _headers,
      );

  Future<Map<String, dynamic>> order(String id) => _client.get(
        'customer-portal/orders/${Uri.encodeComponent(id)}',
        headers: _headers,
      );

  Future<Map<String, dynamic>> invoices({bool? unpaid}) => _client.get(
        'customer-portal/invoices',
        query: {if (unpaid == true) 'unpaid': '1'},
        headers: _headers,
      );

  Future<Map<String, dynamic>> quotes({String? status}) => _client.get(
        'customer-portal/quotes',
        query: {'status': status},
        headers: _headers,
      );

  Future<Map<String, dynamic>> contracts({String? status}) => _client.get(
        'customer-portal/contracts',
        query: {'status': status},
        headers: _headers,
      );

  Future<Map<String, dynamic>> shipments({bool? active}) => _client.get(
        'customer-portal/shipments',
        query: {if (active == true) 'active': '1'},
        headers: _headers,
      );

  // ── Notification preferences ────────────────────────────────────────────

  /// This company's preference matrix, plus the category and channel
  /// definitions needed to render it.
  Future<Map<String, dynamic>> notificationPreferences() => _client.get(
        'customer-portal/notification-preferences',
        headers: _headers,
      );

  /// Merge a sparse preference update into this company's stored matrix.
  ///
  /// Send `{'marketing': {'email': false}}` and only that flips; send the full
  /// matrix to overwrite. The response is the MERGED result and that is what
  /// you should render — echoing the request back shows the customer a matrix
  /// the server never agreed to.
  Future<Map<String, dynamic>> updateNotificationPreferences(
    Map<String, Map<String, bool>> preferences,
  ) =>
      _client.post(
        'customer-portal/notification-preferences',
        body: {'preferences': preferences},
        headers: _headers,
      );

  // ── Order and shipping updates ──────────────────────────────────────────

  /// Which order and shipping updates (`order.shipped`,
  /// `order.out_for_delivery`, `order.delivered`, `order.exception`,
  /// `order.return_label_created`) reach the customer by in-app, email, SMS
  /// or webhook, and the address, number and webhook they go to.
  ///
  /// Read `smsEvents` with `phoneVerified`: texts go out only to a verified
  /// number. Always this site's business, whatever [organizationId] the
  /// portal was opened with.
  Future<Map<String, dynamic>> shippingNotificationPreferences() =>
      _client.get('notifications/preferences', headers: _headers);

  /// A sparse change: pass only what moves. Event maps merge key by key. For
  /// the address, number, URL and secret, [SettingChange.set] replaces and
  /// [SettingChange.clear] removes; leaving one out keeps what's saved. A new
  /// phone number needs [startVerification] before texts go to it.
  Future<Map<String, dynamic>> updateShippingNotificationPreferences({
    Map<String, bool>? inAppEvents,
    Map<String, bool>? emailEvents,
    Map<String, bool>? smsEvents,
    Map<String, bool>? webhookEvents,
    SettingChange? emailAddress,
    SettingChange? phoneNumber,
    SettingChange? webhookUrl,
    SettingChange? webhookSigningSecret,
  }) =>
      _client.patch(
        'notifications/preferences',
        body: {
          if (inAppEvents != null) 'inAppEvents': inAppEvents,
          if (emailEvents != null) 'emailEvents': emailEvents,
          if (smsEvents != null) 'smsEvents': smsEvents,
          if (webhookEvents != null) 'webhookEvents': webhookEvents,
          if (emailAddress != null) 'emailAddress': emailAddress.value,
          if (phoneNumber != null) 'phoneNumber': phoneNumber.value,
          if (webhookUrl != null) 'webhookUrl': webhookUrl.value,
          if (webhookSigningSecret != null)
            'webhookSigningSecret': webhookSigningSecret.value,
        },
        headers: _headers,
      );

  /// Send a verification link (`kind: 'email'`, 15-minute TTL) or a 6-digit
  /// OTP (`kind: 'phone'`, 5 minutes) to [destination].
  ///
  /// A destination stays **inert until verified**. That is the point of the
  /// flow, not an inconvenience in it: without it anyone holding a session
  /// could point a company's notifications at an address they do not control.
  Future<Map<String, dynamic>> startVerification({
    required String kind,
    required String destination,
  }) =>
      _client.post(
        'notifications/preferences/verify',
        body: {'kind': kind, 'destination': destination},
        headers: _headers,
      );

  /// Consume the token from the email link or the SMS code.
  ///
  /// Takes only the token: the server already knows which destination it was
  /// issued for, and accepting a caller-supplied one would let a token minted
  /// for one address verify another.
  Future<Map<String, dynamic>> confirmVerification(String token) =>
      _client.post(
        'notifications/preferences/verify/confirm',
        body: {'token': token},
        headers: _headers,
      );

  // ── Invitations ─────────────────────────────────────────────────────────

  /// Hand a customer-portal invite link out again.
  ///
  /// ROTATES the token — the previous link stops working. That is the point rather
  /// than a side effect: if the reason for resending was "it went to the wrong
  /// address", rotating IS the fix, and reusing the token would leave the wrong
  /// recipient holding a working invitation.
  ///
  /// Rate limited to one send a minute per invitation, answering 429 with a retry
  /// hint — resend mails an address the caller chose, so an unbounded one is a
  /// mail-bombing tool. Refuses a revoked invitation (resending would quietly
  /// un-revoke it) and a fully-redeemed one.
  Future<Map<String, dynamic>> resendCustomerInvite(
    String inviteId, {
    int? expiresInDays,
  }) =>
      _client.post(
        'customer-invites/${Uri.encodeComponent(inviteId)}/resend',
        body: {if (expiresInDays != null) 'expiresInDays': expiresInDays},
        headers: _headers,
      );

  // ── Dispatch ────────────────────────────────────────────────────────────

  /// Dispatch status for a job the customer owns.
  ///
  /// Read `dispatchStatus` (job-level) for "is anyone on the way" and
  /// `assignments[].dispatchStatus` for per-technician detail. They differ on
  /// purpose: the job is `completed` only once the LAST assignee finishes, so
  /// aggregating client-side tells a customer the work is done while someone
  /// is still on site.
  ///
  /// Nothing about the dispatch cascade is exposed — who was offered the job,
  /// who declined, how many were asked. That is staff-internal.
  Future<Map<String, dynamic>> dispatchStatus(String jobId) => _client.get(
        'customer-portal/jobs/${Uri.encodeComponent(jobId)}/eta',
        headers: _headers,
      );

  // ── Subscription ────────────────────────────────────────────────────────

  /// Subscription state plus the org's live offerings.
  ///
  /// Render entitlement from `hasAccess`, never from `status`: a lifetime
  /// purchase has no period to expire, and a cancelled subscription keeps
  /// access until the period already paid for ends.
  Future<Map<String, dynamic>> subscription() =>
      _client.get('customer-portal/subscription', headers: _headers);

  /// Cancel at the end of the paid period.
  ///
  /// Ends the RENEWAL, not the access — the customer keeps everything until
  /// `accessUntil`. Say "active until <that>", because that is what is true.
  Future<Map<String, dynamic>> cancelSubscription() => _client.post(
        'customer-portal/subscription/cancel',
        body: {'resume': false},
        headers: _headers,
      );

  /// Clear a pending cancellation.
  Future<Map<String, dynamic>> resumeSubscription() => _client.post(
        'customer-portal/subscription/cancel',
        body: {'resume': true},
        headers: _headers,
      );

  /// Write a review of the business. It shows once the business approves it.
  /// Check it with `Reviews.check` first.
  Future<Map<String, dynamic>> submitReview(ReviewInput review) =>
      _client.post('customer-portal/reviews',
          body: review.toJson(), headers: _headers);

  /// What the subscription entitles them to.
  ///
  /// When `entitled` is false these are LOCKED previews, not an empty
  /// entitlement — show them beside the offer.
  Future<Map<String, dynamic>> subscriberContent({int? limit}) => _client.get(
        'customer-portal/subscription/content',
        query: {'limit': limit?.toString()},
        headers: _headers,
      );
}

extension BdPortal on BdClient {
  /// The portal for one company.
  ///
  /// Pass [organizationId] from `otherOrgs()` to read or write a different
  /// company's data — notification preferences especially, which are stored
  /// per company.
  PortalResource portal(String sessionToken, {String? organizationId}) =>
      PortalResource(this, sessionToken, organizationId: organizationId);
}

/// For a saved address, number, URL or secret: [SettingChange.set] replaces
/// it and [SettingChange.clear] removes it. Leaving the argument out keeps
/// what's saved.
final class SettingChange {
  const SettingChange.set(String this.value);
  const SettingChange._clear() : value = null;

  static const SettingChange clear = SettingChange._clear();

  /// What goes on the wire: the new value, or null to clear.
  final String? value;
}

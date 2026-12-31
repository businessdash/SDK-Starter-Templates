import BusinessDashKit
import Observation
import UserNotifications
import WatchKit

/// Notifications on the watch, with the answers that need no time on them.
///
/// watchOS decides how often an app may look for news in the background,
/// about once an hour. For alerts that arrive at once, send your own push:
/// the same buttons show on it when its `category` is the table's name and it
/// carries the alert as `alert` (see README > The watch and TV apps).
@MainActor
@Observable
final class Notices: NSObject, WKApplicationDelegate, UNUserNotificationCenterDelegate {
    nonisolated static let refresh = "alerts"
    private static let seenKey = "bd.seen-alerts"

    /// The alert a notification was tapped for.
    var opened: String?

    func applicationDidFinishLaunching() {
        let center = UNUserNotificationCenter.current()
        center.delegate = self
        center.setNotificationCategories(Set(Answers.sets.map { name, set in
            UNNotificationCategory(
                identifier: name,
                actions: set.answers.filter { $0.time != .required }.map { answer in
                    UNNotificationAction(identifier: answer.id, title: answer.label)
                },
                intentIdentifiers: []
            )
        }))
    }

    /// Once signed in: asks to notify, and plans the next look.
    static func start() async {
        _ = try? await UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound])
        let model = await AlertsCenter.model()
        model.onChange = { open in clear(allBut: open) }
        // On screen already, so they don't need to buzz.
        remember(model.alerts ?? [])
        plan()
    }

    /// In the background: sends what's waiting, and buzzes for what's new.
    static func check() async {
        plan()
        let model = await AlertsCenter.model()
        _ = await model.sendDue()
        guard let alerts = await model.load() else { return }
        let seen = Set(UserDefaults.standard.stringArray(forKey: seenKey) ?? [])
        for alert in alerts where !seen.contains(alert.seenKey) { await show(alert) }
        remember(alerts)
    }

    private static func remember(_ alerts: [CustomerAlert]) {
        UserDefaults.standard.set(alerts.map(\.seenKey), forKey: seenKey)
    }

    private static func plan() {
        WKApplication.shared().scheduleBackgroundRefresh(
            withPreferredDate: .now.addingTimeInterval(15 * 60), userInfo: refresh as NSString
        ) { _ in }
    }

    private static func show(_ alert: CustomerAlert) async {
        let content = UNMutableNotificationContent()
        content.title = alert.title
        content.body = alert.body ?? ""
        content.sound = .default
        if Answers.to(alert) != nil { content.categoryIdentifier = alert.object.name }
        if let data = try? JSONEncoder().encode(alert) {
            content.userInfo = ["alert": String(decoding: data, as: UTF8.self)]
        }
        try? await UNUserNotificationCenter.current().add(
            UNNotificationRequest(identifier: alert.id, content: content, trigger: nil)
        )
    }

    /// An alert answered here, or read on another device, leaves the watch.
    private static func clear(allBut open: [CustomerAlert]) {
        let ids = Set(open.map(\.id))
        remember(open)
        Task {
            let center = UNUserNotificationCenter.current()
            let gone = await center.deliveredNotifications().map(\.request.identifier).filter { !ids.contains($0) }
            center.removeDeliveredNotifications(withIdentifiers: gone)
        }
    }

    nonisolated func userNotificationCenter(
        _ center: UNUserNotificationCenter, didReceive response: UNNotificationResponse
    ) async {
        let text = response.notification.request.content.userInfo["alert"] as? String ?? ""
        guard let alert = try? JSONDecoder().decode(CustomerAlert.self, from: Data(text.utf8)) else { return }
        await tapped(response.actionIdentifier, on: alert)
    }

    private func tapped(_ action: String, on alert: CustomerAlert) async {
        guard let set = Answers.to(alert), let answer = set.answers.first(where: { $0.id == action }) else {
            if action == UNNotificationDefaultActionIdentifier { opened = alert.id }
            return
        }
        let model = await AlertsCenter.model()
        guard model.answer(alert, with: answer, from: set) else { return }
        // Its five seconds, while watchOS keeps the app awake for the tap.
        try? await Task.sleep(for: .seconds(AnswerBox.undoTime))
        _ = await model.sendDue()
    }
}

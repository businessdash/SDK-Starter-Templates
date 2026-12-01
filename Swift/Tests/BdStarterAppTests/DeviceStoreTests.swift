// [bd-file:devicestore]
import BdStarterApp // not @testable: only what an app can reach
import BusinessDashKit
import Foundation
import Testing

/// The device store keeps each customer's copy apart, queues what they add,
/// and sends it in order, stopping when BusinessDash can't be reached.
@MainActor
struct DeviceStoreTests {
    private func records(_ titles: [String]) throws -> [DataModelRecord] {
        let json = titles.enumerated().map { #"{"id":"r\#($0.offset)","fields":{"title":"\#($0.element)"}}"# }
        return try JSONDecoder().decode([DataModelRecord].self, from: Data("[\(json.joined(separator: ","))]".utf8))
    }

    @Test func keepsEachCustomersCopyApartAndInOrder() throws {
        let store = BdDeviceStore(inMemory: true)
        store.replaceRecords(try records(["Milk", "Eggs"]), object: "todos", owner: "ana")
        store.replaceRecords(try records(["Bread"]), object: "todos", owner: "ben")

        #expect(store.records(object: "todos", owner: "ana").map { $0.string("title") } == ["Milk", "Eggs"])
        #expect(store.records(object: "todos", owner: "ben").map { $0.string("title") } == ["Bread"])

        // A fresh read replaces the copy rather than adding to it.
        store.replaceRecords(try records(["Eggs"]), object: "todos", owner: "ana")
        #expect(store.records(object: "todos", owner: "ana").map { $0.string("title") } == ["Eggs"])
    }

    @Test func sendsQueuedSubmissionsOldestFirstWithTheirKeys() async {
        let store = BdDeviceStore(inMemory: true)
        let first = store.enqueue(form: "todo-form", data: ["title": "Milk"], owner: "ana")
        let second = store.enqueue(form: "todo-form", data: ["title": "Eggs"], owner: "ana")
        store.enqueue(form: "todo-form", data: ["title": "Not mine"], owner: "ben")

        var sent: [(String, String)] = []
        let result = await store.send(owner: "ana") { _, data, key in
            sent.append((data["title"] ?? "", key))
        }

        #expect(result == BdSendResult(sent: 2, refused: 0, waiting: false))
        #expect(sent.map(\.0) == ["Milk", "Eggs"])
        #expect(sent.map(\.1) == [first.id, second.id])
        #expect(store.queued(owner: "ana").isEmpty)
        #expect(store.queued(owner: "ben").count == 1)
    }

    @Test func stopsWhenOfflineAndKeepsTheRest() async {
        let store = BdDeviceStore(inMemory: true)
        store.enqueue(form: "todo-form", data: ["title": "Milk"], owner: "ana")
        store.enqueue(form: "todo-form", data: ["title": "Eggs"], owner: "ana")

        var tries = 0
        let result = await store.send(owner: "ana") { _, _, _ in
            tries += 1
            throw BdError.transport(underlying: URLError(.notConnectedToInternet))
        }

        #expect(tries == 1)
        #expect(result.waiting)
        #expect(store.queued(owner: "ana").map { $0.data["title"] } == ["Milk", "Eggs"])
    }

    @Test func keepsARefusalWithItsReasonUntilRetried() async {
        let store = BdDeviceStore(inMemory: true)
        let item = store.enqueue(form: "todo-form", data: ["title": ""], owner: "ana")

        let result = await store.send(owner: "ana") { _, _, _ in
            throw BdError.http(status: 422, path: "forms/todo-form", message: "Title is required.")
        }
        #expect(result.refused == 1)
        #expect(store.queued(owner: "ana").first?.refusal != nil)

        // A refused one isn't sent again on its own...
        var tries = 0
        await store.send(owner: "ana") { _, _, _ in tries += 1 }
        #expect(tries == 0)

        // ...only after `retry`.
        store.retry(id: item.id)
        await store.send(owner: "ana") { _, _, _ in tries += 1 }
        #expect(tries == 1)
        #expect(store.queued(owner: "ana").isEmpty)
    }

    @Test func forgetsEverythingOfOneCustomer() throws {
        let store = BdDeviceStore(inMemory: true)
        store.replaceRecords(try records(["Milk"]), object: "todos", owner: "ana")
        store.enqueue(form: "todo-form", data: ["title": "Eggs"], owner: "ana")
        store.enqueue(form: "todo-form", data: ["title": "Bread"], owner: "ben")

        store.forget(owner: "ana")

        #expect(store.records(object: "todos", owner: "ana").isEmpty)
        #expect(store.queued(owner: "ana").isEmpty)
        #expect(store.queued(owner: "ben").count == 1)
    }

    @Test func readsAnUnreachableServerAsOffline() {
        #expect(BdDeviceStore.isUnreachable(BdError.transport(underlying: URLError(.timedOut))))
        #expect(!BdDeviceStore.isUnreachable(BdError.http(status: 500, path: "x", message: nil)))
    }
}

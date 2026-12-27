import AppIntents
import SwiftUI
import WidgetKit

@main
struct DjieWidgets: WidgetBundle {
    var body: some Widget {
        ServerWidget()
        FleetWidget()
    }
}

// MARK: - Data

struct Entry: TimelineEntry {
    let date: Date
    var snapshot: WidgetSnapshot?
    var serverID: String?

    var stale: Bool {
        guard let s = snapshot, s.status == .live else { return false }
        return date.timeIntervalSince(s.updated) >= WidgetSnapshot.staleAfter
    }

    /// Server pilihan, atau yang paling perlu dilihat bila belum memilih.
    var server: WidgetSnapshot.Server? {
        guard let all = snapshot?.servers else { return nil }
        if let serverID { return all.first { $0.id == serverID } }
        return all.max { $0.level < $1.level }.flatMap { $0.level > 0 ? $0 : nil } ?? all.first { $0.state == .online } ?? all.first
    }

    static func sample(_ now: Date = .now) -> Entry {
        func wave(_ base: Double, _ amp: Double, _ n: Int, _ k: Double) -> [Double] { (0..<n).map { base + amp * (sin(Double($0) * k) + sin(Double($0) * k * 2.7)) / 2 } }
        func srv(_ id: String, _ color: String, _ cpu: Double, _ mem: Double, _ disk: Double, _ net: Double) -> WidgetSnapshot.Server {
            .init(id: id, name: id, color: color, state: .online, cpu: cpu, mem: mem, disk: disk, rx: net, tx: net * 0.4,
                  cpuHistory: wave(cpu, 0.12, 30, 0.6), rxHistory: wave(net, net * 0.6, 60, 0.35), txHistory: wave(net * 0.4, net * 0.25, 60, 0.5))
        }
        return Entry(date: now, snapshot: .init(status: .live, updated: now, english: systemEnglish, style: "calm", servers: [
            srv("prod-api", "#3FD0B4", 0.34, 0.61, 0.48, 2_400_000), srv("prod-db", "#F0616D", 0.22, 0.72, 0.66, 860_000),
            srv("staging", "#5B9CF5", 0.08, 0.35, 0.29, 42_000), srv("homelab", "#9D7CF2", 0.12, 0.44, 0.71, 310_000),
        ]))
    }

    static func timeline(server id: String? = nil) -> Timeline<Entry> {
        let now = Date(), s = WidgetSnapshot.load()
        let gap = Double(max(2, s?.interval ?? 5))
        let steps = s?.status == .live ? max(1, Int((WidgetSnapshot.reloadEvery / gap).rounded(.up))) : 1
        var entries = (0..<steps).map { i in
            Entry(date: now.addingTimeInterval(Double(i) * gap), snapshot: s?.rewound(steps - 1 - i), serverID: id)
        }
        // Tandai basi bila app berhenti menulis (macet / dimatikan paksa) tanpa menunggu muat ulang berikutnya
        if let s, s.status == .live {
            let end = s.updated.addingTimeInterval(WidgetSnapshot.staleAfter)
            if end > now { entries.append(Entry(date: end, snapshot: s, serverID: id)) }
        }
        return Timeline(entries: entries, policy: .after(now.addingTimeInterval(300)))
    }
}

struct ServerEntity: AppEntity {
    static let typeDisplayRepresentation: TypeDisplayRepresentation = "Server"
    static let defaultQuery = ServerQuery()
    var id: String
    var name: String
    var displayRepresentation: DisplayRepresentation { DisplayRepresentation(title: "\(name)") }
}

struct ServerQuery: EntityQuery {
    private var all: [ServerEntity] { (WidgetSnapshot.load()?.servers ?? []).map { ServerEntity(id: $0.id, name: $0.name) } }
    func entities(for ids: [String]) async throws -> [ServerEntity] {
        let known = all
        // Pilihan tetap tersimpan walau app sedang tertutup / terkunci
        return ids.map { id in known.first { $0.id == id } ?? ServerEntity(id: id, name: "Server") }
    }
    func suggestedEntities() async throws -> [ServerEntity] { all }
}

struct ChooseServer: WidgetConfigurationIntent {
    static let title: LocalizedStringResource = "Server"
    @Parameter(title: "Server") var server: ServerEntity?
}

struct ServerProvider: AppIntentTimelineProvider {
    func placeholder(in context: Context) -> Entry { .sample() }
    func snapshot(for c: ChooseServer, in context: Context) async -> Entry {
        context.isPreview ? .sample() : Entry(date: .now, snapshot: .load(), serverID: c.server?.id)
    }
    func timeline(for c: ChooseServer, in context: Context) async -> Timeline<Entry> { Entry.timeline(server: c.server?.id) }
}

struct FleetProvider: TimelineProvider {
    func placeholder(in context: Context) -> Entry { .sample() }
    func getSnapshot(in context: Context, completion: @escaping (Entry) -> Void) {
        completion(context.isPreview ? .sample() : Entry(date: .now, snapshot: .load()))
    }
    func getTimeline(in context: Context, completion: @escaping (Timeline<Entry>) -> Void) { completion(Entry.timeline()) }
}

// MARK: - Widget

struct ServerWidget: Widget {
    var body: some WidgetConfiguration {
        AppIntentConfiguration(kind: WidgetKind.server, intent: ChooseServer.self, provider: ServerProvider()) { e in
            Frame(entry: e) { s in
                if let srv = e.server { ServerView(server: srv, updated: s.updated) } else { Message(.missing) }
            }
        }
        .configurationDisplayName("Server")
        .description(W("Trafik, CPU, RAM, dan disk satu server pilihanmu."))
        .supportedFamilies([.systemSmall, .systemMedium])
    }
}

struct FleetWidget: Widget {
    var body: some WidgetConfiguration {
        StaticConfiguration(kind: WidgetKind.fleet, provider: FleetProvider()) { e in
            Frame(entry: e) { s in FleetView(snapshot: s) }
        }
        .configurationDisplayName(W("Semua server"))
        .description(W("Kondisi dan trafik semua server dalam satu widget."))
        .supportedFamilies([.systemMedium, .systemLarge])
    }
}

// MARK: - Bahasa (kamus i18n/en.json yang sama dengan app)

let systemEnglish = Locale.preferredLanguages.first.map { !($0.hasPrefix("id") || $0.hasPrefix("in")) } ?? true
private let english = WidgetSnapshot.load()?.english ?? systemEnglish
private let dict: [String: String] = {
    guard english, let u = Bundle.main.url(forResource: "en", withExtension: "json"), let d = try? Data(contentsOf: u) else { return [:] }
    return (try? JSONDecoder().decode([String: String].self, from: d)) ?? [:]
}()
func W(_ s: String) -> String { dict[s] ?? s }

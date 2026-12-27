import Foundation
import WidgetKit

/// Mengalirkan data Dashboard ke widget desktop. Aktif sendiri selama ada widget Djie Shell yang terpasang,
/// jadi server tetap dipantau walau halaman Dashboard atau jendela app ditutup.
@MainActor
final class WidgetFeed {
    /// Ada widget Djie Shell di desktop / Notification Center.
    private(set) var installed = false {
        didSet {
            guard installed != oldValue else { return }
            if installed {
                activity = ProcessInfo.processInfo.beginActivity(options: .userInitiatedAllowingIdleSystemSleep, reason: "Widget Djie Shell")
            } else if let a = activity {
                ProcessInfo.processInfo.endActivity(a)
                activity = nil
            }
        }
    }

    private weak var app: AppModel?
    private var loop: Task<Void, Never>?
    private var lastReload = Date.distantPast
    private var lastHealth = ""
    /// Mencegah App Nap menunda pemantauan selama widget terpasang (Mac tetap boleh tidur).
    private var activity: NSObjectProtocol?
    /// Jarak pembaruan widget. Perubahan kondisi (server mati / kembali online) selalu langsung dikirim.
    private static let reloadEvery = WidgetSnapshot.reloadEvery

    func start(_ app: AppModel) {
        self.app = app
        loop?.cancel()
        loop = Task { [weak self] in
            var tick = 0
            while !Task.isCancelled {
                guard let self else { return }
                if tick % 4 == 0 { await self.detect() }
                if Task.isCancelled { return }
                self.push()
                tick += 1
                try? await Task.sleep(for: .seconds(5))
            }
        }
    }

    /// Vault dikunci / app ditutup: hapus data server dari berkas widget.
    func stop(_ status: WidgetSnapshot.Status) {
        loop?.cancel()
        loop = nil
        guard installed else { return }
        installed = false
        write(status, servers: [])
        WidgetCenter.shared.reloadAllTimelines()
    }

    private func detect() async {
        var found: Bool = await withCheckedContinuation { c in
            WidgetCenter.shared.getCurrentConfigurations { r in c.resume(returning: ((try? r.get()) ?? []).isEmpty == false) }
        }
        #if DEBUG
        // DJIE_DEMO_WIDGET=1 : anggap widget terpasang (tes tanpa galeri widget)
        if ProcessInfo.processInfo.environment["DJIE_DEMO_WIDGET"] != nil { found = true }
        #endif
        guard !Task.isCancelled, let app, found != installed else { return }
        installed = found
        if found { app.dashboard.start(app) } else { app.stopDashboardIfIdle() }
    }

    private func push() {
        guard installed, let app else { return }
        let servers = app.hosts.compactMap { app.dashboard.tiles[$0.id] }.map(\.widgetServer)
        write(.live, servers: servers)
        let health = servers.map { "\($0.id)\($0.state.rawValue)\($0.level)" }.joined()
        guard health != lastHealth || Date().timeIntervalSince(lastReload) >= max(Self.reloadEvery, Double(app.dashboard.interval)) else { return }
        lastHealth = health
        lastReload = Date()
        WidgetCenter.shared.reloadAllTimelines()
    }

    private func write(_ status: WidgetSnapshot.Status, servers: [WidgetSnapshot.Server]) {
        try? WidgetSnapshot(status: status, updated: Date(), english: AppLanguage.resolved == "en",
                            style: ThemeState.shared.style.rawValue, servers: servers,
                            interval: app?.dashboard.interval).save()
    }
}

extension ServerTile {
    var widgetServer: WidgetSnapshot.Server {
        let s: WidgetSnapshot.Server.State = switch state {
        case .connecting: .connecting
        case .online: .online
        case .offline: .offline
        }
        return .init(id: id, name: host.title, color: host.color, state: s, cpu: cpuNow / 100, mem: memFraction, disk: diskFraction,
                     rx: rx, tx: tx, cpuHistory: cpu.map { $0 / 100 }, rxHistory: rxHistory, txHistory: txHistory)
    }
}

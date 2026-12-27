import Foundation

/// Ringkasan Dashboard yang ditulis app dan dibaca widget desktop.
/// Hanya nama server dan angka pemakaian: tanpa alamat, username, atau kredensial.
struct WidgetSnapshot: Codable {
    struct Server: Codable, Identifiable, Hashable {
        enum State: String, Codable { case connecting, online, offline }
        var id: String
        var name: String
        var color: String
        var state: State
        var cpu = 0.0          // 0...1
        var mem = 0.0
        var disk = 0.0
        var rx = 0.0           // byte per detik
        var tx = 0.0
        var cpuHistory: [Double] = []
        var rxHistory: [Double] = []
        var txHistory: [Double] = []

        /// 0 = aman, 1 = mulai tinggi, 2 = perlu dilihat (sama dengan batas di Dashboard).
        var level: Int {
            if state == .offline { return 2 }
            let m = max(cpu, mem, disk)
            return m >= 0.9 ? 2 : m >= 0.75 ? 1 : 0
        }
    }

    enum Status: String, Codable { case live, locked, closed }

    var status: Status
    var updated: Date
    var english: Bool
    var style: String          // calm | elegant | aurora
    var servers: [Server]
    var interval: Int?         // jeda antar sampel (detik)

    /// Jarak muat ulang widget (detik).
    static let reloadEvery: TimeInterval = 15

    /// Keadaan `n` sampel yang lalu. macOS hanya memuat ulang widget tiap belasan detik, jadi widget memutar
    /// sampel yang terkumpul di antaranya satu per satu supaya angkanya terus bergerak.
    func rewound(_ n: Int) -> WidgetSnapshot {
        guard n > 0 else { return self }
        var s = self
        s.servers = servers.map { v in
            guard v.state == .online, v.rxHistory.count > n + 2, v.txHistory.count > n + 2, v.cpuHistory.count > n + 2 else { return v }
            var v = v
            v.rxHistory.removeLast(n); v.txHistory.removeLast(n); v.cpuHistory.removeLast(n)
            v.rx = v.rxHistory.last ?? 0; v.tx = v.txHistory.last ?? 0
            v.cpu = v.cpuHistory.suffix(3).reduce(0, +) / 3
            return v
        }
        return s
    }

    /// Data dianggap basi bila app tidak menulis lagi selama ini.
    static let staleAfter: TimeInterval = 180

    // MARK: Berkas

    /// Folder rumah asli; di dalam sandbox widget, `NSHomeDirectory()` menunjuk ke container.
    private static var home: String {
        if let pw = getpwuid(getuid()), let dir = pw.pointee.pw_dir { return String(cString: dir) }
        return NSHomeDirectory()
    }

    /// Harus cocok dengan pengecualian sandbox di DjieShellWidget.entitlements.
    static var folder: URL { URL(fileURLWithPath: home).appendingPathComponent("Library/Application Support/Djie Shell/widget", isDirectory: true) }

    private static var file: URL {
        var id = Bundle.main.bundleIdentifier ?? "com.djieshell.app"
        if id.hasSuffix(".widget") { id.removeLast(".widget".count) }
        return folder.appendingPathComponent("\(id).json")
    }

    func save() throws {
        let fm = FileManager.default
        try fm.createDirectory(at: Self.folder, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        try JSONEncoder().encode(self).write(to: Self.file, options: .atomic)
        try fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: Self.file.path)
    }

    static func load() -> WidgetSnapshot? {
        guard let d = try? Data(contentsOf: file) else { return nil }
        return try? JSONDecoder().decode(WidgetSnapshot.self, from: d)
    }
}

enum WidgetKind {
    static let server = "DjieServer"
    static let fleet = "DjieFleet"
}

import Foundation
import Observation
import SwiftUI

enum Config {
    /// Folder data app: `Library/Application Support/Djie Shell`.
    static let appSupport: URL = {
        let url = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("Djie Shell", isDirectory: true)
        try? FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        return url
    }()

    static var vaultPath: String { appSupport.appendingPathComponent("vault.djie").path }

    /// OAuth Client ID Google (tipe iOS), sama dengan versi macOS: vault di Google Drive dipakai bersama.
    static let googleClientID = "311371837872-fj25ea2esclbv4kt79beo4edjsutaig2.apps.googleusercontent.com"

    /// Core menyimpan `~/.ssh/known_hosts` di bawah `$HOME`; di iOS root container tidak bisa ditulis,
    /// jadi `HOME` diarahkan ke folder data app sebelum core dipakai.
    static func prepareEnvironment() {
        setenv("HOME", appSupport.path, 1)
    }
}

/// Layar awal: sambutan (login Google / tanpa akun) → buat password atau pulihkan dari Drive → app.
enum Phase { case welcome, createPassword, restore, locked, main }

/// Keadaan satu tunnel port forwarding.
struct TunnelState {
    enum Status: Equatable { case starting, running, failed(String) }
    var status: Status
    var forward: LocalForward?
}

/// Halaman yang didorong di tab Hosts (terminal atau SFTP).
enum Route: Hashable {
    case terminal(UUID)
    case sftp(UUID)
    case server(UUID)
    case docker(UUID)
}

enum SyncState: Equatable {
    case off, idle, syncing, synced(Date), needsLogin, failed(String)
}

@MainActor
@Observable
final class AppModel {
    var phase: Phase
    var hosts: [Host] = []
    var keys: [SshKey] = []
    var snippets: [Snippet] = []
    var forwards: [PortForward] = []
    var databases: [DbConnection] = []
    /// Koneksi database yang terbuka & tumpukan navigasi tab Database.
    var dbWorkspaces: [DbWorkspace] = []
    var dbRoutes: [UUID] = []
    /// Tunnel yang sedang berjalan, per id aturan.
    var tunnels: [String: TunnelState] = [:]
    var sessions: [TerminalSession] = []
    /// Sesi yang sedang dibuka di layar terminal.
    var activeSession: TerminalSession?
    /// Koneksi SFTP yang terbuka, per host.
    var sftpSessions: [SftpSession] = []
    /// Panel Info & Kelola Server yang terbuka, per host.
    var serverPanels: [ServerPanel] = []
    var dockerPanels: [DockerPanel] = []
    /// Status live semua server (mode Dashboard di halaman Hosts).
    let dashboard = DashboardModel()
    /// Tumpukan navigasi tab Hosts.
    var routes: [Route] = []
    var toast: String?
    /// Tab yang aktif (bisa dipindah dari menu Pengaturan).
    var selectedTab = 0

    /// Email Google yang terhubung ke vault (nil = tanpa akun).
    var accountEmail: String?
    var sync: SyncState = .off
    /// Selama onboarding: akun Google yang baru login & salinan vault dari Drive (jika ada).
    var pendingAccountEmail: String?
    var pendingRemoteBlob: Data?
    var profileName: String? = UserDefaults.standard.string(forKey: "profile.name")
    /// Foto profil Google (hanya disimpan di perangkat ini).
    var profilePicture: URL? = UserDefaults.standard.string(forKey: "profile.picture").flatMap(URL.init(string:))

    private var vault: Vault?
    @ObservationIgnored private var syncTask: Task<Void, Never>?

    init() {
        Config.prepareEnvironment()
        phase = vaultExists(path: Config.vaultPath) ? .locked : .welcome
        if phase == .locked { autoUnlock() }
        #if DEBUG
        if ProcessInfo.processInfo.arguments.contains("-DjieDemoList") { UserDefaults.standard.set(false, forKey: "hosts.dashboard") }
        if ProcessInfo.processInfo.arguments.contains("-DjieDemo") { loadDemo() }
        #endif
    }

    #if DEBUG
    /// Vault sementara berisi contoh data (build debug, argumen `-DjieDemo`). Vault asli tidak disentuh.
    var demoTab: Int = {
        let a = ProcessInfo.processInfo.arguments
        return a.firstIndex(of: "-DjieDemoTab").flatMap { a.indices.contains($0 + 1) ? Int(a[$0 + 1]) : nil } ?? 0
    }()

    private func loadDemo() {
        let path = FileManager.default.temporaryDirectory.appendingPathComponent("djie-demo-\(UUID()).djie").path
        guard let v = try? Vault.create(path: path, password: "demo-password") else { return }
        let samples: [(String, String, String?, [String], String, String)] = [
            ("prod-api", "10.0.1.10", "Production", ["api", "prod"], "#3FD0B4", "ubuntu"),
            ("prod-db", "10.0.1.20", "Production", ["postgres"], "#F0616D", "postgres"),
            ("staging", "staging.djie.id", "Staging", ["web"], "#5B9CF5", "deploy"),
            ("homelab", "192.168.1.5", nil, ["pi"], "#9D7CF2", "pi"),
            ("proxmox", "192.168.1.2", nil, [], "#F2A65A", "root"),
        ]
        let key = try? v.generateKey(label: "iPhone")
        for (label, hostname, group, tags, color, user) in samples {
            var h = Host.blank()
            h.label = label; h.hostname = hostname; h.group = group; h.tags = tags; h.color = color; h.username = user
            if label.hasPrefix("prod"), let key { h.auth = .key; h.keyId = key.id }
            _ = try? v.upsertHost(host: h)
        }
        _ = try? v.generateKey(label: "MacBook")
        _ = try? v.upsertSnippet(snippet: Snippet(id: "", label: "Cek disk", command: "df -h", updatedAt: 0, deleted: false))
        _ = try? v.upsertSnippet(snippet: Snippet(id: "", label: "Update sistem", command: "sudo apt update && sudo apt upgrade -y", updatedAt: 0, deleted: false))
        _ = try? v.upsertSnippet(snippet: Snippet(id: "", label: "Log nginx", command: "tail -f /var/log/nginx/error.log", updatedAt: 0, deleted: false))
        // DJIE_DEMO_SSH="user@host:port" + DJIE_DEMO_KEY=<private key OpenSSH>: host uji (mis. sshd sementara di Mac)
        let env = ProcessInfo.processInfo.environment
        var testHost: Host?
        if let target = env["DJIE_DEMO_SSH"], let at = target.firstIndex(of: "@"), let colon = target.lastIndex(of: ":"),
           let pem = env["DJIE_DEMO_KEY"]?.replacingOccurrences(of: "\\n", with: "\n"),
           let k = try? v.importKey(label: "mac-test", privateKey: pem, passphrase: nil) {
            var h = Host.blank()
            h.label = env["DJIE_DEMO_TEST_LABEL"] ?? "mac-test"; h.username = String(target[..<at])
            h.hostname = String(target[target.index(after: at)..<colon]); h.port = UInt16(target[target.index(after: colon)...]) ?? 22
            h.auth = .key; h.keyId = k.id; h.color = "#F2A65A"; h.group = "Uji"
            // Server uji membuat host key baru tiap dijalankan
            try? KnownHostsFile.remove(host: h.hostname, port: h.port)
            try? KnownHostsFile.remove(host: "localhost", port: h.port)
            testHost = try? v.upsertHost(host: h)
            // DJIE_DEMO_ALL_LOCAL=1: semua host contoh memakai server uji (Dashboard penuh online, untuk promo)
            if env["DJIE_DEMO_ALL_LOCAL"] == "1" {
                for var other in v.hosts() where other.id != testHost?.id {
                    other.hostname = h.hostname; other.port = h.port; other.username = h.username
                    other.auth = .key; other.keyId = k.id
                    _ = try? v.upsertHost(host: other)
                }
            }
        }
        vault = v
        reload()
        phase = .main
        let args = ProcessInfo.processInfo.arguments
        if args.contains("-DjieDemoDb") {
            // Database SQLite contoh di folder sementara
            let file = FileManager.default.temporaryDirectory.appendingPathComponent("djie-demo-\(UUID()).sqlite").path
            var c = DbConnection.blank(DbPreset.forEngine(.sqlite))
            c.label = "Toko Contoh"; c.filePath = file
            if let saved = try? v.upsertDatabase(conn: c) {
                reload()
                Task {
                    if let s = try? await DbSession.connect(conn: saved, ssh: nil) {
                        _ = try? await s.run(sql: "CREATE TABLE pelanggan (id INTEGER PRIMARY KEY, nama TEXT, kota TEXT, saldo INTEGER)")
                        let rows = [("Budi", "Medan"), ("Siti", "Bandung"), ("Andi", "Surabaya"), ("Rina", "Makassar"), ("Joko", "Solo")]
                        for (i, r) in rows.enumerated() {
                            _ = try? await s.run(sql: "INSERT INTO pelanggan (nama, kota, saldo) VALUES ('\(r.0)', '\(r.1)', \((i + 1) * 125000))")
                        }
                    }
                    openDatabase(saved)
                }
            }
        }
        if let h = testHost {
            // Host di belakang "bastion": sshd yang sama dicapai sebagai localhost dari sisi jump host
            var j = h
            j.id = ""; j.label = "via-jump"; j.hostname = "localhost"; j.jumpHostId = h.id; j.color = "#9D7CF2"
            let viaJump = try? v.upsertHost(host: j)
            if let web = env["DJIE_DEMO_WEB_PORT"].flatMap(UInt16.init) {
                _ = try? v.upsertForward(forward: PortForward(id: "", label: "Web uji", hostId: h.id, kind: .local, bindAddress: "127.0.0.1",
                                                              bindPort: 8080, destHost: "127.0.0.1", destPort: web, updatedAt: 0, deleted: false))
            }
            reload()
            if args.contains("-DjieDemoSftp") { openSftp(h) }
            if args.contains("-DjieDemoTerm") { connect(h) }
            if args.contains("-DjieDemoJump"), let vj = viaJump { connect(vj) }
            if args.contains("-DjieDemoTunnel"), let f = forwards.first { startTunnel(f) }
            if args.contains("-DjieDemoServer") { openServer(h) }
            if args.contains("-DjieDemoDocker") { openDocker(h) }
            if args.contains("-DjieDemoDashboard") { UserDefaults.standard.set(true, forKey: "hosts.dashboard") }
            // -DjieDemoType "teks": ketik teks di terminal (uji autocomplete)
            if let i = args.firstIndex(of: "-DjieDemoType"), args.indices.contains(i + 1) {
                connect(h)
                let text = args[i + 1], s = activeSession
                Task { try? await Task.sleep(for: .seconds(4)); s?.send(text) }
            }
        }
    }
    #endif

    // MARK: Vault

    func createVault(password: String) async throws {
        let path = Config.vaultPath
        let v = try await Task.detached { try Vault.create(path: path, password: password) }.value
        if let email = pendingAccountEmail { try v.setAccountEmail(email: email) }
        open(v)
        BiometricUnlock.store(key: v.exportKey())
    }

    /// Pulihkan vault dari Google Drive di perangkat ini (master password yang sama dengan perangkat lain).
    func restore(password: String) async throws {
        guard let blob = pendingRemoteBlob else { return }
        let path = Config.vaultPath
        try blob.write(to: URL(fileURLWithPath: path), options: .atomic)
        do {
            let v = try await Task.detached { try Vault.unlock(path: path, password: password) }.value
            if let email = pendingAccountEmail { try v.setAccountEmail(email: email) }
            pendingRemoteBlob = nil
            open(v)
            BiometricUnlock.store(key: v.exportKey())
        } catch {
            try? FileManager.default.removeItem(atPath: path)
            throw error
        }
    }

    func unlock(password: String) async throws {
        let path = Config.vaultPath
        let v = try await Task.detached { try Vault.unlock(path: path, password: password) }.value
        open(v)
        BiometricUnlock.store(key: v.exportKey())
    }

    func unlockWithBiometrics() async throws {
        let key = try await BiometricUnlock.retrieve()
        let path = Config.vaultPath
        let v = try await Task.detached { try Vault.unlockWithKey(path: path, key: key) }.value
        open(v)
    }

    /// Buka vault tanpa password saat app dibuka (kunci di Keychain iPhone ini), kecuali pengguna memilih
    /// "Kunci otomatis: setiap app dibuka". Bila gagal, layar kunci biasa tetap tampil.
    private func autoUnlock() {
        guard !ProcessInfo.processInfo.arguments.contains("-DjieDemo"),
              AutoLock.current != .launch, let key = BiometricUnlock.retrieveSilently() else { return }
        let path = Config.vaultPath
        Task {
            if let v = try? await Task.detached(operation: { try Vault.unlockWithKey(path: path, key: key) }).value {
                open(v)
            }
        }
    }

    @ObservationIgnored private var backgroundedAt: Date?

    /// App ke latar belakang / kembali: terapkan pilihan "Kunci otomatis".
    func scene(active: Bool) {
        guard phase == .main else { return }
        if !active {
            backgroundedAt = Date()
            if AutoLock.current == .background { lock() }
            return
        }
        if AutoLock.current == .idle15, let t = backgroundedAt, Date().timeIntervalSince(t) > 15 * 60 {
            lock()
        }
        backgroundedAt = nil
    }

    func lock() {
        syncTask?.cancel()
        dashboard.stop()
        let sftp = sftpSessions, panels = serverPanels, docker = dockerPanels
        sftpSessions = []
        serverPanels = []
        dockerPanels = []
        Task {
            for p in panels { await p.close() }
            for d in docker { await d.close() }
        }
        routes = []
        Task { for s in sftp { await s.close() } }
        sessions.forEach { $0.disconnect() }
        sessions = []
        activeSession = nil
        vault = nil
        hosts = []; keys = []; snippets = []; forwards = []; databases = []
        dbWorkspaces = []; dbRoutes = []
        stopAllTunnels()
        withAnimation(.djie) { phase = .locked }
    }

    private func open(_ v: Vault) {
        vault = v
        reload()
        accountEmail = v.accountEmail()
        sync = accountEmail == nil ? .off : .idle
        withAnimation(.djie) { phase = .main }
        if accountEmail != nil { syncNow() }
    }

    // MARK: Akun Google & sync

    /// Login Google. `true` = vault sudah ada di Drive (perlu dipulihkan), `false` = buat vault baru.
    /// Jika vault sudah terbuka, akun langsung dihubungkan dan disinkron.
    func signInGoogle() async throws -> Bool {
        let r = try await GoogleAuth().signIn()
        UserDefaults.standard.set(r.name, forKey: "profile.name")
        UserDefaults.standard.set(r.picture, forKey: "profile.picture")
        profileName = r.name
        profilePicture = r.picture.flatMap(URL.init(string:))
        pendingAccountEmail = r.email
        if let vault {
            try vault.setAccountEmail(email: r.email)
            accountEmail = r.email
            sync = .idle
            syncNow()
            return false
        }
        if let file = try await DriveClient.find() {
            pendingRemoteBlob = try await DriveClient.download(file)
            return true
        }
        return false
    }

    /// Ambil nama & foto profil Google jika belum tersimpan (akun yang login sebelum fitur ini ada).
    func refreshProfile() async {
        guard accountEmail != nil, profilePicture == nil || profileName == nil, GoogleTokens.hasRefreshToken,
              let token = try? await GoogleTokens.validAccessToken() else { return }
        var req = URLRequest(url: URL(string: "https://www.googleapis.com/oauth2/v3/userinfo")!)
        req.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        guard let (data, _) = try? await URLSession.shared.data(for: req),
              let info = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return }
        if let name = info["name"] as? String {
            UserDefaults.standard.set(name, forKey: "profile.name")
            profileName = name
        }
        if let pic = info["picture"] as? String {
            UserDefaults.standard.set(pic, forKey: "profile.picture")
            withAnimation(.djie) { profilePicture = URL(string: pic) }
        }
    }

    /// Putuskan Google: vault tetap di perangkat ini, salinan di Drive tidak dihapus.
    func disconnectGoogle() {
        GoogleTokens.forget()
        try? vault?.setAccountEmail(email: nil)
        accountEmail = nil
        profileName = nil
        profilePicture = nil
        UserDefaults.standard.removeObject(forKey: "profile.name")
        UserDefaults.standard.removeObject(forKey: "profile.picture")
        withAnimation(.djie) { sync = .off }
    }

    /// Keluar & hapus vault dari perangkat ini → kembali ke layar sambutan (salinan Drive tetap ada).
    func signOutAndErase() {
        disconnectGoogle()
        lock()
        try? FileManager.default.removeItem(atPath: Config.vaultPath)
        BiometricUnlock.forget()
        pendingRemoteBlob = nil
        pendingAccountEmail = nil
        withAnimation(.djie) { phase = .welcome }
    }

    private func scheduleSync() {
        guard accountEmail != nil else { return }
        syncTask?.cancel()
        syncTask = Task { [weak self] in
            try? await Task.sleep(for: .seconds(2.5))
            guard !Task.isCancelled else { return }
            await self?.performSync()
        }
    }

    func syncNow() {
        guard accountEmail != nil else { return }
        syncTask?.cancel()
        syncTask = Task { [weak self] in await self?.performSync() }
    }

    private func performSync() async {
        guard let vault else { return }
        guard GoogleTokens.hasRefreshToken else {
            withAnimation(.djie) { sync = .needsLogin }
            return
        }
        withAnimation(.djie) { sync = .syncing }
        do {
            if let remote = try await DriveClient.find() {
                let blob = try await DriveClient.download(remote)
                let outcome = try vault.mergeRemote(blob: blob)
                if outcome.localChanged { withAnimation(.djie) { reload() } }
                if outcome.remoteOutdated { try await DriveClient.upload(try vault.encryptedBlob(), replacing: remote) }
            } else {
                try await DriveClient.upload(try vault.encryptedBlob(), replacing: nil)
            }
            withAnimation(.djie) { sync = .synced(Date()) }
        } catch is CancellationError {
        } catch DriveError.notSignedIn {
            withAnimation(.djie) { sync = .needsLogin }
        } catch {
            withAnimation(.djie) { sync = .failed(error.djieMessage) }
        }
    }

    private func reload() {
        guard let vault else { return }
        hosts = vault.hosts()
        keys = vault.keys()
        snippets = vault.snippets()
        forwards = vault.forwards()
        databases = vault.databases()
    }

    /// Setelah setiap perubahan data: muat ulang tampilan & jadwalkan sync.
    private func changed() {
        withAnimation(.djie) { reload() }
        scheduleSync()
    }

    func flash(_ message: String) {
        withAnimation(.djie) { toast = message }
        DispatchQueue.main.asyncAfter(deadline: .now() + 2.4) { [self] in
            if toast == message { withAnimation(.djie) { toast = nil } }
        }
    }

    // MARK: Hosts

    func save(_ host: Host) throws {
        guard let vault else { return }
        _ = try vault.upsertHost(host: host)
        changed()
    }

    func delete(_ host: Host) {
        try? vault?.deleteHost(id: host.id)
        changed()
    }

    func host(id: String?) -> Host? { id.flatMap { id in hosts.first { $0.id == id } } }
    func key(id: String?) -> SshKey? { id.flatMap { id in keys.first { $0.id == id } } }

    /// Target jump host (ProxyJump) untuk host, jika diatur dan bukan dirinya sendiri.
    func jumpTarget(for h: Host) -> SshTarget? {
        guard let j = host(id: h.jumpHostId), j.id != h.id else { return nil }
        return sshTarget(for: j)
    }

    func sshTarget(for h: Host) -> SshTarget {
        let k = key(id: h.keyId)
        return SshTarget(hostname: h.hostname, port: h.port, username: h.username,
                         password: h.auth == .password ? h.password : nil,
                         privateKey: h.auth == .key ? k?.privateKey : nil,
                         passphrase: h.auth == .key ? k?.passphrase : nil,
                         useAgent: false, proxy: h.proxy)
    }

    // MARK: Terminal

    /// Buka sesi baru ke host dan tampilkan.
    /// Buka sesi terminal baru ke host dan tampilkan. `cd`: folder awal (dari SFTP).
    func connect(_ host: Host, cd: String? = nil, run: String? = nil) {
        var startup = [host.startupSnippet ?? ""].filter { !$0.isEmpty }
        if let cd { startup.append("cd '" + cd.replacingOccurrences(of: "'", with: "'\\''") + "'") }
        if let run { startup.append(run) }
        let s = TerminalSession(host: host, target: sshTarget(for: host), jump: jumpTarget(for: host),
                                startup: startup.isEmpty ? nil : startup.joined(separator: " && "),
                                snippets: { [weak self] in self?.snippets ?? [] })
        sessions.append(s)
        activeSession = s
        s.connect()
        routes.append(.terminal(s.id))
    }

    // MARK: Database

    func save(_ c: DbConnection) {
        _ = try? vault?.upsertDatabase(conn: c)
        changed()
    }

    func delete(_ c: DbConnection) {
        try? vault?.deleteDatabase(id: c.id)
        changed()
    }

    func openDatabase(_ c: DbConnection) {
        let w = DbWorkspace(conn: c)
        dbWorkspaces.append(w)
        dbRoutes.append(w.id)
    }

    /// Sambungkan workspace (tunnel lewat host SSH & jump host-nya jika diatur).
    func connect(_ w: DbWorkspace) async {
        let h = host(id: w.conn.sshHostId)
        await w.connect(ssh: h.map(sshTarget(for:)), jump: h.flatMap(jumpTarget(for:)))
    }

    // MARK: Port forwarding

    func save(_ f: PortForward) {
        _ = try? vault?.upsertForward(forward: f)
        changed()
    }

    func delete(_ f: PortForward) {
        stopTunnel(f)
        try? vault?.deleteForward(id: f.id)
        changed()
    }

    /// Jalankan aturan forwarding lokal (-L) lewat core.
    func startTunnel(_ f: PortForward) {
        guard let h = host(id: f.hostId) else { flash(L("Host untuk aturan ini tidak ditemukan")); return }
        tunnels[f.id] = TunnelState(status: .starting)
        let target = sshTarget(for: h), jump = jumpTarget(for: h)
        Task {
            do {
                let t = try await LocalForward.start(jump: jump, target: target, bindAddress: f.bindAddress, bindPort: f.bindPort,
                                                     destHost: f.destHost, destPort: f.destPort)
                if tunnels[f.id]?.status == .starting {
                    withAnimation(.djie) { tunnels[f.id] = TunnelState(status: .running, forward: t) }
                } else {
                    await t.stop()
                }
            } catch {
                withAnimation(.djie) { tunnels[f.id] = TunnelState(status: .failed(error.djieMessage)) }
            }
        }
    }

    func stopTunnel(_ f: PortForward) {
        let t = tunnels[f.id]?.forward
        withAnimation(.djie) { tunnels[f.id] = nil }
        Task { await t?.stop() }
    }

    private func stopAllTunnels() {
        let all = tunnels.values.compactMap(\.forward)
        tunnels = [:]
        Task { for t in all { await t.stop() } }
    }

    /// Kembali dari latar belakang: tunnel yang koneksinya putus dijalankan ulang.
    func resumeTunnels() {
        for f in forwards {
            guard let st = tunnels[f.id], st.status == .running, let t = st.forward, !t.isAlive() else { continue }
            Task { await t.stop() }
            startTunnel(f)
        }
    }

    // MARK: Info & Kelola Server

    func openServer(_ host: Host) {
        let p: ServerPanel
        if let old = serverPanels.first(where: { $0.host.id == host.id }) {
            p = old
        } else {
            p = ServerPanel(host: host, target: sshTarget(for: host), jump: jumpTarget(for: host))
            serverPanels.append(p)
        }
        routes.append(.server(p.id))
    }

    func openDocker(_ host: Host) {
        let p: DockerPanel
        if let old = dockerPanels.first(where: { $0.host.id == host.id }) {
            p = old
        } else {
            p = DockerPanel(host: host, target: sshTarget(for: host), jump: jumpTarget(for: host))
            dockerPanels.append(p)
        }
        routes.append(.docker(p.id))
    }

    // MARK: SFTP

    /// Buka (atau lanjutkan) penjelajah SFTP untuk host.
    func openSftp(_ host: Host) {
        let s: SftpSession
        if let old = sftpSessions.first(where: { $0.host.id == host.id }) {
            s = old
        } else {
            s = SftpSession(host: host, target: sshTarget(for: host), jump: jumpTarget(for: host))
            sftpSessions.append(s)
        }
        routes.append(.sftp(s.id))
    }

    func close(_ s: TerminalSession) {
        s.disconnect()
        sessions.removeAll { $0 === s }
        if activeSession === s { activeSession = nil }
    }

    /// Kembali dari latar belakang: iOS memutus koneksi, jadi sambung ulang sesi yang terputus.
    func resumeSessions() {
        for s in sessions where s.status.isDropped { s.connect() }
        resumeTunnels()
    }

    // MARK: Keychain

    func generateKey(label: String) throws -> SshKey? {
        guard let vault else { return nil }
        let k = try vault.generateKey(label: label)
        changed()
        return k
    }

    func importKey(label: String, privateKey: String, passphrase: String?) throws {
        guard let vault else { return }
        _ = try vault.importKey(label: label, privateKey: privateKey, passphrase: passphrase)
        changed()
    }

    func renameKey(_ key: SshKey, to label: String) {
        try? vault?.renameKey(id: key.id, label: label)
        changed()
    }

    func deleteKey(_ key: SshKey) {
        try? vault?.deleteKey(id: key.id)
        changed()
    }

    // MARK: Snippets

    func save(_ snippet: Snippet) {
        _ = try? vault?.upsertSnippet(snippet: snippet)
        changed()
    }

    func delete(_ snippet: Snippet) {
        try? vault?.deleteSnippet(id: snippet.id)
        changed()
    }

    // MARK: Impor host

    func importCheck(_ hosts: [ImportedHost]) -> [ImportedHost] {
        vault?.importCheck(hosts: hosts) ?? hosts
    }

    func importHosts(_ hosts: [ImportedHost]) throws -> ImportReport {
        guard let vault else { throw CoreError.NotFound }
        let report = try vault.importHosts(hosts: hosts)
        changed()
        return report
    }
}

extension Host: Identifiable {
    static func blank() -> Host {
        Host(id: "", hostname: "", label: "", group: nil, tags: [], color: Theme.hostColors[0],
             port: 22, username: "root", auth: .password, password: nil, keyId: nil,
             agentForwarding: false, startupSnippet: nil, jumpHostId: nil, proxy: nil, env: [],
             charset: "UTF-8", terminalTheme: nil, credentialId: nil, updatedAt: 0, deleted: false)
    }

    var title: String { label.isEmpty ? hostname : label }
    var address: String { port == 22 ? "\(username)@\(hostname)" : "\(username)@\(hostname):\(port)" }
}

extension SshKey: Identifiable {}
extension Snippet: Identifiable {}

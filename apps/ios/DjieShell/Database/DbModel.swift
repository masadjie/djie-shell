import SwiftUI

/// Layanan database siap pakai. Beberapa memakai protokol engine lain (mis. CockroachDB = PostgreSQL).
struct DbPreset: Identifiable, Hashable {
    let id: String
    let name: String
    let engine: DbEngine
    let port: UInt16
    let tls: Bool
    let color: String
    let abbr: String
    let hint: String

    static let all: [DbPreset] = [
        DbPreset(id: "postgres", name: "PostgreSQL", engine: .postgres, port: 5432, tls: false, color: "#336791", abbr: "PG", hint: L("Database relasional open source")),
        DbPreset(id: "mysql", name: "MySQL", engine: .mysql, port: 3306, tls: false, color: "#00758F", abbr: "My", hint: L("Database relasional populer")),
        DbPreset(id: "mariadb", name: "MariaDB", engine: .mariadb, port: 3306, tls: false, color: "#C0765A", abbr: "Ma", hint: L("Turunan MySQL")),
        DbPreset(id: "sqlserver", name: "SQL Server", engine: .sqlserver, port: 1433, tls: false, color: "#CC2927", abbr: "MS", hint: "Microsoft SQL Server / MSSQL"),
        DbPreset(id: "sqlite", name: "SQLite", engine: .sqlite, port: 0, tls: false, color: "#0F80CC", abbr: "SL", hint: L("File database lokal")),
        DbPreset(id: "redis", name: "Redis", engine: .redis, port: 6379, tls: false, color: "#DC382D", abbr: "Rd", hint: "Key-value in-memory"),
        DbPreset(id: "mongodb", name: "MongoDB", engine: .mongodb, port: 27017, tls: false, color: "#47A248", abbr: "Mg", hint: L("Database dokumen")),
        DbPreset(id: "clickhouse", name: "ClickHouse", engine: .clickhouse, port: 8123, tls: false, color: "#E8B500", abbr: "CH", hint: L("Analitik kolumnar (HTTP)")),
        // Kompatibel protokol
        DbPreset(id: "cockroach", name: "CockroachDB", engine: .postgres, port: 26257, tls: true, color: "#6933FF", abbr: "Cr", hint: L("Protokol PostgreSQL")),
        DbPreset(id: "timescale", name: "TimescaleDB", engine: .postgres, port: 5432, tls: false, color: "#FDB515", abbr: "Ts", hint: L("Time-series di atas PostgreSQL")),
        DbPreset(id: "yugabyte", name: "YugabyteDB", engine: .postgres, port: 5433, tls: false, color: "#FF6E42", abbr: "Yb", hint: L("Protokol PostgreSQL")),
        DbPreset(id: "supabase", name: "Supabase", engine: .postgres, port: 5432, tls: true, color: "#3ECF8E", abbr: "Sb", hint: L("Postgres terkelola")),
        DbPreset(id: "neon", name: "Neon", engine: .postgres, port: 5432, tls: true, color: "#00E599", abbr: "Ne", hint: "Postgres serverless"),
        DbPreset(id: "rds-pg", name: "Amazon RDS PostgreSQL", engine: .postgres, port: 5432, tls: true, color: "#FF9900", abbr: "RP", hint: "AWS RDS / Aurora PostgreSQL"),
        DbPreset(id: "rds-my", name: "Amazon Aurora MySQL", engine: .mysql, port: 3306, tls: true, color: "#FF9900", abbr: "RM", hint: "AWS RDS / Aurora MySQL"),
        DbPreset(id: "tidb", name: "TiDB", engine: .mysql, port: 4000, tls: false, color: "#E30C34", abbr: "Ti", hint: L("Protokol MySQL")),
        DbPreset(id: "planetscale", name: "PlanetScale", engine: .mysql, port: 3306, tls: true, color: "#111111", abbr: "PS", hint: "MySQL serverless"),
        DbPreset(id: "percona", name: "Percona Server", engine: .mysql, port: 3306, tls: false, color: "#E4512B", abbr: "Pc", hint: L("Turunan MySQL")),
        DbPreset(id: "azure-sql", name: "Azure SQL", engine: .sqlserver, port: 1433, tls: true, color: "#0078D4", abbr: "Az", hint: L("SQL Server di Azure")),
        DbPreset(id: "valkey", name: "Valkey", engine: .redis, port: 6379, tls: false, color: "#6983FF", abbr: "Vk", hint: L("Protokol Redis")),
        DbPreset(id: "dragonfly", name: "Dragonfly", engine: .redis, port: 6379, tls: false, color: "#8B5CF6", abbr: "Df", hint: L("Protokol Redis")),
        DbPreset(id: "upstash", name: "Upstash Redis", engine: .redis, port: 6379, tls: true, color: "#00E9A3", abbr: "Up", hint: "Redis serverless"),
        DbPreset(id: "atlas", name: "MongoDB Atlas", engine: .mongodb, port: 27017, tls: true, color: "#00684A", abbr: "At", hint: L("Tempel URI mongodb+srv:// di kolom host")),
    ]

    static func forEngine(_ e: DbEngine) -> DbPreset { all.first { $0.engine == e }! }
    static func find(_ c: DbConnection) -> DbPreset {
        all.first { $0.color.uppercased() == c.color.uppercased() && $0.engine == c.engine } ?? forEngine(c.engine)
    }
}

extension DbEngine {
    var title: String { DbPreset.forEngine(self).name }
    var isSQL: Bool { self != .redis && self != .mongodb }
    var placeholderQuery: String {
        switch self {
        case .redis: "GET key\nHGETALL user:1"
        case .mongodb: "db.users.find({\"aktif\": true})"
        case .sqlserver: "SELECT TOP 100 * FROM dbo.users"
        default: "SELECT * FROM users LIMIT 100;"
        }
    }
}

extension DbConnection {
    static func blank(_ p: DbPreset) -> DbConnection {
        DbConnection(id: "", label: "", engine: p.engine, host: p.engine == .sqlite ? "" : "127.0.0.1", port: p.port,
                     username: defaultUser(p.engine), password: nil, database: "", filePath: "", tls: p.tls,
                     sshHostId: nil, color: p.color, updatedAt: 0, deleted: false)
    }

    static func defaultUser(_ e: DbEngine) -> String {
        switch e {
        case .postgres: "postgres"
        case .mysql, .mariadb: "root"
        case .sqlserver: "sa"
        case .clickhouse: "default"
        default: ""
        }
    }

    var title: String { label.isEmpty ? (engine == .sqlite ? (filePath as NSString).lastPathComponent : host) : label }
}

extension DbConnection: Identifiable {}

/// Database bawaan sistem: disembunyikan di grup tersendiri seperti phpMyAdmin.
extension DbEngine {
    var systemDatabases: Set<String> {
        switch self {
        case .mysql, .mariadb: ["information_schema", "mysql", "performance_schema", "sys"]
        case .sqlserver: ["master", "tempdb", "model", "msdb"]
        case .clickhouse: ["system", "INFORMATION_SCHEMA", "information_schema"]
        case .mongodb: ["admin", "local", "config"]
        default: []
        }
    }

    /// Engine yang bisa membaca tabel database lain tanpa pindah koneksi.
    var listsAcrossDatabases: Bool {
        switch self {
        case .postgres, .redis: false
        default: true
        }
    }

    var supportsStructure: Bool { isSQL }
}

/// Satu koneksi database yang terbuka: daftar database & tabel, data per halaman, dan editor query.
@MainActor
@Observable
final class DbWorkspace: Identifiable {
    enum Status: Equatable { case connecting, ready, failed(String) }

    let id = UUID()
    var conn: DbConnection
    var status: Status = .connecting
    var databases: [String] = []
    var tables: [String: [DbTable]] = [:]
    var activeDatabase: String?
    var loading = false
    var error: String?

    // Data tabel
    var table: DbTable?
    var page: QueryResult?
    var pageSize: UInt32 = 50
    var offset: UInt64 = 0
    var totalRows: UInt64?
    var search = ""

    // Query
    var query = ""
    /// Hasil tiap statement (multi-query), urut sesuai skrip.
    var results: [StatementResult] = []
    /// Lama seluruh skrip (ms).
    var scriptMs: UInt64?
    /// Naik setiap kali query dijalankan (tampilan hasil mulai dari awal).
    var runSerial = 0
    /// Hasil pertama yang berisi baris (atau hasil pertama).
    var result: QueryResult? { (results.first { !$0.result.columns.isEmpty } ?? results.first)?.result }
    var history: [String] = []

    @ObservationIgnored private var session: DbSession?
    @ObservationIgnored private var ssh: SshTarget?
    @ObservationIgnored private var jump: SshTarget?

    init(conn: DbConnection) {
        self.conn = conn
        query = conn.engine.placeholderQuery
    }

    var userDatabases: [String] { databases.filter { !conn.engine.systemDatabases.contains($0) } }
    var systemDatabases: [String] { databases.filter { conn.engine.systemDatabases.contains($0) } }

    func connect(ssh: SshTarget?, jump: SshTarget?) async {
        self.ssh = ssh
        self.jump = jump
        withAnimation(.djie) { status = .connecting }
        do {
            let s = try await DbSession.connectVia(conn: conn, jump: jump, ssh: ssh)
            session = s
            var dbs = (try? await s.databases()) ?? []
            if conn.engine == .sqlite { dbs = ["main"] }
            let fallback: String? = switch conn.engine {
                case .sqlite: "main"
                case .postgres: "postgres"
                case .redis: "0"
                default: nil
            }
            withAnimation(.djie) {
                databases = dbs
                activeDatabase = conn.database.isEmpty ? fallback : conn.database
                status = .ready
            }
        } catch {
            withAnimation(.djie) { status = .failed(error.djieMessage) }
        }
    }

    func close() {
        session = nil
    }

    func loadTables(_ db: String) async {
        guard let session else { return }
        loading = true
        defer { loading = false }
        do {
            let t: [DbTable]
            if conn.engine.listsAcrossDatabases {
                t = try await session.tablesIn(database: db)
            } else {
                if activeDatabase != db { try await useDatabase(db) }
                t = try await self.session!.tables()
            }
            withAnimation(.djie) { tables[db] = t }
        } catch { fail(error) }
    }

    /// Jadikan database aktif (USE / SELECT n / sambung ulang untuk PostgreSQL).
    private func useDatabase(_ db: String) async throws {
        guard let session else { return }
        if try await session.useDatabase(name: db) {
            activeDatabase = db
            return
        }
        var c = conn
        c.database = db
        self.session = try await DbSession.connectVia(conn: c, jump: jump, ssh: ssh)
        conn = c
        activeDatabase = db
    }

    func openTable(_ t: DbTable, in db: String) async {
        if activeDatabase != db, conn.engine != .sqlite {
            do { try await useDatabase(db) } catch { fail(error); return }
        }
        withAnimation(.djie) {
            table = t
            page = nil
            offset = 0
            search = ""
            totalRows = t.rows
            error = nil
        }
        if let session { query = session.pageSql(schema: t.schema, table: t.name, limit: 100, offset: 0) }
        await loadPage()
        if conn.engine.isSQL, (t.rows ?? 0) < 2_000_000, let session,
           let n = try? await session.countRows(schema: t.schema, table: t.name), table?.name == t.name {
            withAnimation(.djieSnappy) { totalRows = n }
        }
    }

    func loadPage() async {
        guard let session, let t = table else { return }
        loading = true
        defer { loading = false }
        do {
            let text = search.trimmingCharacters(in: .whitespaces)
            let r: QueryResult
            if text.isEmpty || !conn.engine.isSQL {
                r = try await session.page(schema: t.schema, table: t.name, limit: pageSize, offset: offset)
            } else {
                var cols = page?.columns ?? []
                if cols.isEmpty { cols = (try? await session.columns(schema: t.schema, table: t.name))?.rows.compactMap { $0.first ?? nil } ?? [] }
                let f = cols.map { DbFilter(column: $0, op: "LIKE %...%", value: text) }
                r = try await session.search(schema: t.schema, table: t.name, filters: f, any: true, limit: pageSize, offset: offset)
            }
            withAnimation(.djieSnappy) { page = r }
        } catch { fail(error) }
    }

    func next() async { offset += UInt64(pageSize); await loadPage() }
    func prev() async { offset = offset >= UInt64(pageSize) ? offset - UInt64(pageSize) : 0; await loadPage() }

    /// Jalankan `text` (teks yang diblok) atau seluruh isi editor. Semua statement dijalankan;
    /// tiap statement punya hasilnya sendiri. Teks di editor tidak diubah.
    func run(_ text: String? = nil) async {
        guard let session else { return }
        let sql = (text ?? query).trimmingCharacters(in: .whitespacesAndNewlines)
        guard !sql.isEmpty else { return }
        loading = true
        defer { loading = false }
        do {
            let script = try await session.runScript(database: nil, sql: sql)
            withAnimation(.djie) {
                results = script.results
                scriptMs = script.elapsedMs
                runSerial += 1
                error = script.error.map { e in script.errorIndex.map { L("Statement ke-{} gagal: {}", $0, e) } ?? e }
                history.removeAll { $0 == sql }
                history.insert(sql, at: 0)
                if history.count > 30 { history.removeLast() }
            }
        } catch { fail(error) }
    }

    /// Saran kolom tabel yang disebut di query, untuk kata `word` di posisi `caret` (UTF-16).
    func suggestColumns(caret: Int, word: String) async -> [ColumnHit] {
        guard let session else { return [] }
        return await session.columnSuggestions(sql: query, caret: UInt32(max(0, caret)), word: word, database: nil, limit: 30)
    }

    private func fail(_ e: Error) { withAnimation(.djie) { error = e.djieMessage } }
}

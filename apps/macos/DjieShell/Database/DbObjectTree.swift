import AppKit
import SwiftUI

/// Isi satu database di pohon, dikelompokkan seperti Object Explorer SSMS: Tables, Views, Programmability
/// (Stored Procedures, Functions, Database Triggers, Assemblies, Types, Rules, Defaults, Plan Guides, Sequences)
/// lengkap dengan jumlahnya. PostgreSQL/MySQL: Views, Functions, Procedures; SQLite: Views.
/// Folder objek dimuat saat pertama dibuka (lalu disimpan); folder tanpa izin ditandai "tidak ada akses".
/// Klik ganda objek = definisinya di tab SQL baru; klik kanan = salin nama & skrip bantu.
struct DbObjectFolders: View {
    @Environment(AppModel.self) private var model
    @Bindable var ws: DbWorkspace
    let db: String
    let filter: String

    private static let programmability: [DbFolder] = [
        .procedures, .tableFunctions, .scalarFunctions, .aggregateFunctions, .databaseTriggers,
        .assemblies, .userDataTypes, .userTableTypes, .rules, .defaults, .planGuides, .sequences,
    ]
    private static let functions: [DbFolder] = [.tableFunctions, .scalarFunctions, .aggregateFunctions]
    private static let types: [DbFolder] = [.userDataTypes, .userTableTypes]

    var body: some View {
        let f = ws.objectFolders
        let tables = ws.dbTables[db] ?? []
        VStack(alignment: .leading, spacing: 1) {
            folder(.tables, level: 1, tables: tables.filter { !$0.isView })
            if f.contains(.views) { folder(.views, level: 1, tables: tables.filter(\.isView)) }
            if ws.conn.engine != .sqlserver {
                if f.contains(.functions) { folder(.functions, level: 1) }
                if f.contains(.procedures) { folder(.procedures, level: 1) }
            } else if groupVisible(Self.programmability) {
                groupRow("Programmability", "Programmability", level: 1, inside: Self.programmability)
                if groupOpen("Programmability", Self.programmability) {
                    folder(.procedures, level: 2)
                    if groupVisible(Self.functions) {
                        groupRow("FunctionsGroup", "Functions", level: 2, inside: Self.functions)
                        if groupOpen("FunctionsGroup", Self.functions) {
                            ForEach(Self.functions, id: \.self) { folder($0, level: 3) }
                        }
                    }
                    folder(.databaseTriggers, level: 2)
                    folder(.assemblies, level: 2)
                    if groupVisible(Self.types) {
                        groupRow("TypesGroup", "Types", level: 2, inside: Self.types)
                        if groupOpen("TypesGroup", Self.types) {
                            ForEach(Self.types, id: \.self) { folder($0, level: 3) }
                        }
                    }
                    ForEach([DbFolder.rules, .defaults, .planGuides, .sequences], id: \.self) { folder($0, level: 2) }
                }
            }
        }
    }

    // MARK: Nama & ikon

    /// Nama folder seperti di SSMS (tidak diterjemahkan).
    private func title(_ f: DbFolder) -> String {
        switch f {
        case .tables: "Tables"
        case .views: "Views"
        case .procedures: ws.conn.engine == .sqlserver ? "Stored Procedures" : "Procedures"
        case .functions: "Functions"
        case .tableFunctions: "Table-valued Functions"
        case .scalarFunctions: "Scalar-valued Functions"
        case .aggregateFunctions: "Aggregate Functions"
        case .databaseTriggers: "Database Triggers"
        case .assemblies: "Assemblies"
        case .userDataTypes: "User-Defined Data Types"
        case .userTableTypes: "User-Defined Table Types"
        case .rules: "Rules"
        case .defaults: "Defaults"
        case .planGuides: "Plan Guides"
        case .sequences: "Sequences"
        }
    }

    static func icon(_ k: DbObjectKind) -> String {
        switch k {
        case .table: "tablecells"
        case .view: "eye"
        case .procedure: "gearshape"
        case .function, .scalarFunction: "function"
        case .tableFunction: "tablecells.badge.ellipsis"
        case .aggregateFunction: "sum"
        case .databaseTrigger: "bolt"
        case .assembly: "shippingbox"
        case .userDataType: "textformat"
        case .userTableType: "square.grid.3x2"
        case .rule: "checkmark.seal"
        case .default: "equal.square"
        case .planGuide: "map"
        case .sequence: "number"
        case .other: "chevron.left.forwardslash.chevron.right"
        }
    }

    static func tint(_ k: DbObjectKind) -> Color {
        switch k {
        case .view: Color(hex: "#0EA5E9")
        case .procedure: Color(hex: "#8B5CF6")
        case .function, .scalarFunction, .tableFunction, .aggregateFunction: Color(hex: "#10B981")
        case .databaseTrigger: Color(hex: "#F59E0B")
        case .sequence: Color(hex: "#EC4899")
        default: Color(hex: "#64748B")
        }
    }

    /// Nama berskema untuk tampilan (dbo.nama); MySQL/SQLite tanpa schema (schema = database).
    private func shownName(_ schema: String, _ name: String) -> String {
        schema.isEmpty || [.mysql, .mariadb, .sqlite, .clickhouse].contains(ws.conn.engine) ? name : "\(schema).\(name)"
    }

    private func matches(_ schema: String, _ name: String) -> Bool {
        filter.isEmpty || name.localizedCaseInsensitiveContains(filter) || "\(schema).\(name)".localizedCaseInsensitiveContains(filter)
    }

    private func key(_ name: String) -> String { DbWorkspace.folderKey(db, name) }

    // MARK: Grup (Programmability, Functions, Types)

    /// Saat mencari: grup hanya tampil bila ada folder di dalamnya yang punya objek cocok.
    private func groupVisible(_ inside: [DbFolder]) -> Bool {
        filter.isEmpty || inside.contains { f in (ws.folderItems[key("\(f)")] ?? []).contains { matches($0.schema, $0.name) } }
    }

    private func groupOpen(_ k: String, _ inside: [DbFolder]) -> Bool {
        !filter.isEmpty || ws.openFolders.contains(key(k))
    }

    private func groupRow(_ k: String, _ title: String, level: Int, inside: [DbFolder]) -> some View {
        let open = groupOpen(k, inside)
        var total: UInt64 = 0
        var known = true
        for f in inside {
            if let n = ws.folderCount(db, f).count { total += n } else { known = false }
        }
        let label = title + (k != "Programmability" && known ? " (\(total.formatted()))" : "")
        return FolderRow(open: open, title: label, error: nil, loading: false, level: level) {
            Task { await ws.toggleFolder(db, key: k, folder: nil) }
        }
    }

    // MARK: Folder

    @ViewBuilder private func folder(_ f: DbFolder, level: Int, tables: [DbTable]? = nil) -> some View {
        let k = key("\(f)")
        let items: [DbObject]? = tables == nil ? ws.folderItems[k] : nil
        let hasHit = tables.map { $0.contains { matches($0.schema, $0.name) } } ?? (items?.contains { matches($0.schema, $0.name) } ?? false)
        if filter.isEmpty || hasHit {
            // Tables terbuka sejak awal sampai ditutup sendiri (kunci "!closed")
            let open = !filter.isEmpty || (f == .tables ? !ws.openFolders.contains(k + "!closed") : ws.openFolders.contains(k))
            let (count, error) = ws.folderCount(db, f)
            let loading = ws.loadingFolders.contains(k)
            FolderRow(open: open, title: title(f) + (count.map { " (\($0.formatted()))" } ?? ""), error: error, loading: loading, level: level) {
                if f == .tables {
                    withAnimation(.djieSnappy) {
                        if ws.openFolders.contains(k + "!closed") { ws.openFolders.remove(k + "!closed") } else { ws.openFolders.insert(k + "!closed") }
                    }
                } else {
                    Task { await ws.toggleFolder(db, key: "\(f)", folder: f) }
                }
            }
            if open { contents(f, level: level + 1, tables: tables, items: items, error: error, loading: loading) }
        }
    }

    @ViewBuilder private func contents(_ f: DbFolder, level: Int, tables: [DbTable]?, items: [DbObject]?, error: String?, loading: Bool) -> some View {
        if let tables {
            let shown = Array(tables.filter { matches($0.schema, $0.name) }.prefix(800))
            if shown.isEmpty { empty(level) }
            ForEach(shown, id: \.name) { t in
                TableRow(table: t, engine: ws.conn.engine,
                         selected: ws.selectedDb == db && ws.selectedTable?.name == t.name && ws.selectedTable?.schema == t.schema) {
                    Task { await ws.openTable(t, in: db) }
                }
                .padding(.leading, indent(level) - 8)
                .contextMenu { menu(DbObject(schema: t.schema, name: t.name, kind: t.isView ? .view : .table, params: nil, info: nil)) }
                .transition(.opacity)
            }
        } else if let items {
            let objs = Array(items.filter { matches($0.schema, $0.name) }.prefix(800))
            if objs.isEmpty { empty(level) }
            ForEach(Array(objs.enumerated()), id: \.offset) { _, o in objectRow(o, level: level) }
        } else if error == nil {
            HStack(spacing: 6) {
                ProgressView().controlSize(.mini)
                Text(L("Memuat…")).font(.system(size: 11)).foregroundStyle(.tertiary)
            }
            .padding(.leading, indent(level) + 4).frame(height: 22)
            .onAppear { if !loading { Task { await ws.loadFolder(db, f) } } }
        }
    }

    private func indent(_ level: Int) -> CGFloat { 8 + CGFloat(level) * 14 }

    private func empty(_ level: Int) -> some View {
        Text(L("Kosong")).font(.system(size: 11)).foregroundStyle(.tertiary)
            .padding(.leading, indent(level) + 18).padding(.vertical, 3)
    }

    private func objectRow(_ o: DbObject, level: Int) -> some View {
        let info = o.params.flatMap { $0 > 0 ? L("{} param", $0) : nil } ?? o.info
        let name = shownName(o.schema, o.name)
        return HStack(spacing: 7) {
            Image(systemName: Self.icon(o.kind)).font(.system(size: 10.5)).foregroundStyle(Self.tint(o.kind)).frame(width: 14)
            Text(name).font(.system(size: 12)).lineLimit(1).truncationMode(.middle)
            Spacer(minLength: 4)
            if let info {
                Text(info).font(.system(size: 9.5)).foregroundStyle(.tertiary).lineLimit(1).frame(maxWidth: 90, alignment: .trailing)
            }
        }
        .padding(.leading, indent(level)).padding(.trailing, 8)
        .frame(height: 24)
        .contentShape(Rectangle())
        .onTapGesture(count: 2) { openDefinition(o) }
        .help(L("{} — klik ganda untuk melihat definisi", name))
        .contextMenu { menu(o) }
    }

    // MARK: Aksi

    /// Menu klik kanan objek: Salin nama, lalu aksi sesuai jenis.
    @ViewBuilder private func menu(_ o: DbObject) -> some View {
        Button(L("Salin nama")) {
            let name = ws.quotedName(o.schema, o.name)
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString(name, forType: .string)
            model.flash(L("Disalin: {}", name))
        }
        switch o.kind {
        case .table:
            Button("SELECT TOP 100") { script(o, .selectTop, run: true) }
        case .view:
            Button("SELECT TOP 100") { script(o, .selectTop, run: true) }
            Button(L("Tampilkan definisi")) { openDefinition(o) }
        case .procedure:
            Button(L("Tampilkan definisi")) { openDefinition(o) }
            Button(L("Buat skrip EXEC")) { script(o, .exec, run: false) }
        case .function, .scalarFunction, .tableFunction, .aggregateFunction:
            Button(L("Tampilkan definisi")) { openDefinition(o) }
            Button(L("Buat skrip panggilan")) { script(o, .call, run: false) }
        case .sequence:
            Button(L("Tampilkan definisi")) { openDefinition(o) }
            Button("SELECT NEXT VALUE FOR") { script(o, .nextValue, run: false) }
        default:
            Button(L("Tampilkan definisi")) { openDefinition(o) }
        }
    }

    private func script(_ o: DbObject, _ kind: DbScriptKind, run: Bool) {
        Task {
            guard let sql = await ws.objectScript(db, o, kind) else { return }
            ws.putInEditor(db, sql)
            if run { await ws.run() }
        }
    }

    /// Definisi objek di tab SQL baru (tab database baru di bar atas, koneksi yang sama). Bisa disalin & diubah.
    private func openDefinition(_ o: DbObject) {
        Task {
            guard let sql = await ws.objectDefinition(db, o) else { return }
            let tab = ws.cloneWithSql(db, sql)
            tab.caption = shownName(o.schema, o.name)
            model.addDbTab(tab)
        }
    }
}

/// Baris folder: panah, ikon folder kuning, judul + jumlah, keterangan error (mis. "tidak ada akses").
private struct FolderRow: View {
    let open: Bool
    let title: String
    let error: String?
    let loading: Bool
    let level: Int
    var onTap: () -> Void
    @State private var hover = false

    var body: some View {
        Button(action: onTap) {
            HStack(spacing: 6) {
                Image(systemName: "chevron.right").font(.system(size: 8, weight: .bold)).foregroundStyle(.tertiary)
                    .rotationEffect(.degrees(open ? 90 : 0)).frame(width: 10)
                Image(systemName: open ? "folder.fill" : "folder").font(.system(size: 11)).foregroundStyle(Color(hex: "#EAB308"))
                VStack(alignment: .leading, spacing: 0) {
                    Text(title).font(.system(size: 12)).foregroundStyle(.secondary).lineLimit(1)
                    if let error {
                        Text(error).font(.system(size: 10)).foregroundStyle(.orange).lineLimit(1).help(error)
                    }
                }
                Spacer(minLength: 0)
                if loading { ProgressView().controlSize(.mini) }
            }
            .padding(.leading, 8 + CGFloat(level) * 14).padding(.trailing, 8)
            .frame(minHeight: 24)
            .background(hover ? Theme.ink.opacity(0.05) : .clear, in: RoundedRectangle(cornerRadius: 6, style: .continuous))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { hover = $0 }
    }
}

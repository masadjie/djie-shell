import AppKit
import SwiftUI

// MARK: - Grid hasil

/// Grid hasil query. Sel bisa diblok seperti spreadsheet: klik, seret, Shift+klik, klik nomor baris (satu baris)
/// atau judul kolom (satu kolom). ⌘C menyalin blok sebagai teks bertab (bisa ditempel ke Excel/Numbers),
/// ⌘A memilih semua. Lebar kolom bisa diseret di garis kanan judul kolom; klik ganda garis = pas dengan isi.
struct ResultGrid: View {
    let result: QueryResult
    var rowOffset = 0
    /// Kolom yang nilainya disorot sebagai badge (mis. "Kunci" di tab Struktur).
    var highlightColumn: String? = nil
    /// Dipanggil saat grid diklik (tampilan bertumpuk: grid aktif untuk tombol Ekspor CSV di atas).
    var onActivate: (() -> Void)? = nil

    struct Cell: Equatable {
        var r: Int
        var c: Int
    }

    @State private var custom: [Int: CGFloat] = [:]
    @State private var resizeStart: CGFloat?
    @State private var anchor: Cell?
    @State private var focus: Cell?
    @State private var copied: String?
    @FocusState private var focused: Bool

    private static let rowH: CGFloat = 26
    private static let headH: CGFloat = 28
    private static let numW: CGFloat = 52
    private static let charW: CGFloat = 7.4
    private let space = "resultGrid"

    private var baseWidths: [CGFloat] {
        result.columns.enumerated().map { i, name in
            if name == highlightColumn { return 112 }
            let sample = result.rows.prefix(60).map { ($0[safe: i] ?? nil)?.count ?? 4 }.max() ?? 4
            return min(360, max(70, CGFloat(max(name.count, sample)) * Self.charW + 22))
        }
    }

    private var lastCol: Int { max(0, result.columns.count - 1) }
    private var lastRow: Int { max(0, result.rows.count - 1) }

    /// Blok terpilih: (baris, kolom) rentang tertutup.
    private var selection: (rows: ClosedRange<Int>, cols: ClosedRange<Int>)? {
        guard let a = anchor, let f = focus, !result.rows.isEmpty, !result.columns.isEmpty else { return nil }
        return (min(a.r, f.r)...max(a.r, f.r), min(a.c, f.c)...max(a.c, f.c))
    }

    var body: some View {
        let w = zip(baseWidths.indices, baseWidths).map { custom[$0] ?? $1 }
        let sel = selection
        ScrollView([.horizontal, .vertical]) {
            LazyVStack(alignment: .leading, spacing: 0, pinnedViews: [.sectionHeaders]) {
                SwiftUI.Section {
                    ForEach(result.rows.indices, id: \.self) { r in
                        row(r, widths: w, sel: sel)
                    }
                } header: {
                    header(w, sel: sel)
                }
            }
            .coordinateSpace(.named(space))
            .gesture(cellDrag(w))
        }
        .background(Theme.bg)
        .focusable()
        .focusEffectDisabled()
        .focused($focused)
        .onCopyCommand {
            guard let text = selectedText(headers: false) else { return [] }
            flashCopied(text)
            return [NSItemProvider(object: text as NSString)]
        }
        .onKeyPress(phases: .down) { press in
            guard press.modifiers.contains(.command) else {
                if press.key == .escape, anchor != nil { anchor = nil; focus = nil; return .handled }
                return .ignored
            }
            switch press.characters.lowercased() {
            case "a": selectAll(); return .handled
            case "c": copy(headers: press.modifiers.contains(.shift)); return .handled
            default: return .ignored
            }
        }
        .contextMenu {
            Button(L("Salin")) { copy(headers: false) }.disabled(selection == nil)
            Button(L("Salin dengan judul kolom")) { copy(headers: true) }.disabled(selection == nil)
            Divider()
            Button(L("Pilih semua")) { selectAll() }.disabled(result.rows.isEmpty)
        }
        .overlay(alignment: .bottom) {
            if let copied {
                Text(copied)
                    .font(.caption).padding(.horizontal, 12).padding(.vertical, 6)
                    .background(.ultraThickMaterial, in: Capsule()).padding(10)
                    .transition(.move(edge: .bottom).combined(with: .opacity))
            }
        }
        .animation(.djie, value: copied)
    }

    // MARK: Baris & judul

    private func row(_ r: Int, widths w: [CGFloat], sel: (rows: ClosedRange<Int>, cols: ClosedRange<Int>)?) -> some View {
        let rowSel = sel.map { $0.rows.contains(r) } ?? false
        return HStack(spacing: 0) {
            Text("\(rowOffset + r + 1)").font(.system(size: 10.5, design: .monospaced))
                .foregroundStyle(rowSel ? AnyShapeStyle(Theme.accent) : AnyShapeStyle(.tertiary))
                .frame(width: Self.numW - 8, alignment: .trailing).padding(.trailing, 8)
            ForEach(result.columns.indices, id: \.self) { c in
                let on = rowSel && sel!.cols.contains(c)
                Group {
                    if result.columns[c] == highlightColumn {
                        keyCell(result.rows[r][safe: c] ?? nil)
                    } else {
                        cell(result.rows[r][safe: c] ?? nil)
                    }
                }
                .frame(width: w[c], height: Self.rowH, alignment: .leading)
                .background(on ? Theme.accent.opacity(0.22) : .clear)
                .overlay(alignment: .trailing) { Rectangle().fill(Theme.ink.opacity(0.05)).frame(width: 1) }
            }
        }
        .frame(height: Self.rowH)
        .background(r % 2 == 1 ? Theme.ink.opacity(0.025) : .clear)
    }

    private func header(_ w: [CGFloat], sel: (rows: ClosedRange<Int>, cols: ClosedRange<Int>)?) -> some View {
        HStack(spacing: 0) {
            Text("#").frame(width: Self.numW - 8, alignment: .trailing).padding(.trailing, 8).foregroundStyle(.tertiary)
                .contentShape(Rectangle())
                .onTapGesture { selectAll() }
                .help(L("Pilih semua (⌘A)"))
            ForEach(result.columns.indices, id: \.self) { c in
                let colSel = sel.map { $0.cols.contains(c) && $0.rows == 0...lastRow } ?? false
                Text(result.columns[c]).lineLimit(1).truncationMode(.tail)
                    .padding(.leading, 8).padding(.trailing, 6)
                    .frame(width: w[c], height: Self.headH, alignment: .leading)
                    .foregroundStyle(colSel ? AnyShapeStyle(Theme.accent) : AnyShapeStyle(.primary))
                    .contentShape(Rectangle())
                    .onTapGesture { selectColumn(c) }
                    .help(result.columns[c])
                    .overlay(alignment: .trailing) { grip(c, current: w[c]) }
            }
        }
        .font(.system(size: 11.5, weight: .semibold))
        .frame(height: Self.headH)
        .background(.bar)
        .overlay(alignment: .bottom) { Divider() }
    }

    /// Garis di kanan judul kolom: seret = ubah lebar, klik ganda = pas dengan isi.
    private func grip(_ c: Int, current: CGFloat) -> some View {
        Rectangle()
            .fill(Theme.ink.opacity(0.12)).frame(width: 1)
            .frame(width: 7, height: Self.headH)
            .contentShape(Rectangle())
            .onHover { inside in
                if inside { NSCursor.resizeLeftRight.push() } else { NSCursor.pop() }
            }
            .gesture(
                DragGesture(minimumDistance: 1)
                    .onChanged { v in
                        if resizeStart == nil { resizeStart = current }
                        custom[c] = max(40, (resizeStart ?? current) + v.translation.width)
                    }
                    .onEnded { _ in resizeStart = nil }
            )
            .onTapGesture(count: 2) { autofit(c) }
            .help(L("Seret untuk mengubah lebar kolom, klik ganda untuk menyesuaikan isi"))
    }

    private func autofit(_ c: Int) {
        let longest = result.rows.prefix(2000).map { ($0[safe: c] ?? nil)?.count ?? 4 }.max() ?? 4
        custom[c] = min(1200, max(40, CGFloat(max(result.columns[c].count, longest)) * Self.charW + 24))
    }

    // MARK: Blok sel

    private func cellAt(_ p: CGPoint, widths w: [CGFloat]) -> (cell: Cell, rowHeader: Bool)? {
        guard !result.rows.isEmpty, !w.isEmpty else { return nil }
        let r = min(lastRow, max(0, Int(floor((p.y - Self.headH) / Self.rowH))))
        if p.x < Self.numW { return (Cell(r: r, c: 0), true) }
        var x = Self.numW
        for (i, cw) in w.enumerated() {
            x += cw
            if p.x < x { return (Cell(r: r, c: i), false) }
        }
        return (Cell(r: r, c: lastCol), false)
    }

    private func cellDrag(_ w: [CGFloat]) -> some Gesture {
        DragGesture(minimumDistance: 0, coordinateSpace: .named(space))
            .onChanged { v in
                guard v.startLocation.y >= Self.headH, let hit = cellAt(v.location, widths: w) else { return }
                let starting = v.translation == .zero
                if starting {
                    focused = true
                    onActivate?()
                    guard let start = cellAt(v.startLocation, widths: w) else { return }
                    let shift = NSEvent.modifierFlags.contains(.shift)
                    if start.rowHeader {
                        if !(shift && anchor != nil) { anchor = Cell(r: start.cell.r, c: 0) }
                        focus = Cell(r: start.cell.r, c: lastCol)
                    } else {
                        if !(shift && anchor != nil) { anchor = start.cell }
                        focus = start.cell
                    }
                    return
                }
                // Seret dari nomor baris = blok baris utuh
                if let start = cellAt(v.startLocation, widths: w), start.rowHeader {
                    focus = Cell(r: hit.cell.r, c: lastCol)
                } else {
                    focus = hit.cell
                }
            }
    }

    private func selectAll() {
        guard !result.rows.isEmpty, !result.columns.isEmpty else { return }
        focused = true
        onActivate?()
        anchor = Cell(r: 0, c: 0)
        focus = Cell(r: lastRow, c: lastCol)
    }

    private func selectColumn(_ c: Int) {
        guard !result.rows.isEmpty else { return }
        focused = true
        onActivate?()
        if NSEvent.modifierFlags.contains(.shift), let a = anchor {
            anchor = Cell(r: 0, c: a.c)
        } else {
            anchor = Cell(r: 0, c: c)
        }
        focus = Cell(r: lastRow, c: c)
    }

    /// Blok terpilih sebagai teks bertab (TSV); NULL ditulis kosong.
    private func selectedText(headers: Bool) -> String? {
        guard let sel = selection else { return nil }
        func clean(_ v: String?) -> String {
            (v ?? "").replacingOccurrences(of: "\t", with: " ").replacingOccurrences(of: "\r\n", with: " ").replacingOccurrences(of: "\n", with: " ")
        }
        var lines: [String] = []
        if headers { lines.append(sel.cols.map { clean(result.columns[$0]) }.joined(separator: "\t")) }
        for r in sel.rows {
            lines.append(sel.cols.map { clean(result.rows[r][safe: $0] ?? nil) }.joined(separator: "\t"))
        }
        return lines.joined(separator: "\n")
    }

    private func copy(headers: Bool) {
        guard let text = selectedText(headers: headers) else { return }
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(text, forType: .string)
        flashCopied(text)
    }

    private func flashCopied(_ text: String) {
        guard let sel = selection else { return }
        let n = sel.rows.count * sel.cols.count
        let msg = n == 1 ? L("Disalin: {}", text.prefix(40)) : L("{} sel disalin", n)
        copied = msg
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.4) { if copied == msg { copied = nil } }
    }

    // MARK: Sel

    @ViewBuilder private func keyCell(_ v: String?) -> some View {
        let key = v ?? ""
        let color: Color = key == "PRI" ? Color(hex: "#F59E0B") : key == "UNI" ? Theme.accent3 : Theme.accent2
        HStack {
            if !key.isEmpty {
                Label(key == "PRI" ? "PRIMARY" : key == "UNI" ? "UNIQUE" : key == "MUL" ? "INDEX" : key, systemImage: "key.fill")
                    .font(.system(size: 10, weight: .bold)).foregroundStyle(color)
                    .padding(.horizontal, 6).padding(.vertical, 2)
                    .background(color.opacity(0.14), in: Capsule())
            }
        }
        .padding(.leading, 8)
    }

    private func cell(_ v: String?) -> some View {
        Group {
            if let v {
                Text(v.replacingOccurrences(of: "\n", with: " ⏎ ")).lineLimit(1).truncationMode(.tail)
            } else {
                Text("NULL").italic().foregroundStyle(.tertiary)
            }
        }
        .font(.system(size: 12, design: .monospaced))
        .padding(.leading, 8).padding(.trailing, 4)
    }
}

// MARK: - Hasil multi-query

/// Ringkasan satu hasil: "1.155 baris" / "✓ 3 baris terpengaruh".
func dbResultSummary(_ r: QueryResult) -> String {
    if r.columns.isEmpty { return r.affected.map { L("✓ {} baris terpengaruh", $0) } ?? L("✓ Selesai") }
    let rows = L10n.shared.english ? "\(r.rows.count.formatted()) rows" : "\(r.rows.count.formatted()) baris"
    return rows + (r.truncated ? " " + L("(dipotong)") : "")
}

/// Semua hasil ditumpuk dari atas ke bawah seperti SSMS: tinggi dibagi rata (minimal 120 pt per grid), splitter
/// di antara grid bisa diseret, lebih dari muat → bisa di-scroll. Strip tipis per grid (hanya bila lebih dari satu
/// hasil): "Hasil 1 · 1.155 baris", tombol lipat, Ekspor CSV hasil itu. Teks query tidak diulang di sini.
struct StackedResults: View {
    @Bindable var ws: DbWorkspace
    @State private var heights: [Int: CGFloat] = [:]
    @State private var collapsed: Set<Int> = []
    @State private var dragStart: CGFloat?

    private let stripH: CGFloat = 20
    private let splitH: CGFloat = 6
    private let minH: CGFloat = 120
    private let noteH: CGFloat = 34

    var body: some View {
        GeometryReader { geo in
            let list = ws.results
            let multi = list.count > 1
            let open = list.indices.filter { !collapsed.contains($0) }
            // Hasil tanpa kolom (INSERT/UPDATE/…) cukup satu baris keterangan
            let grids = open.filter { !list[$0].result.columns.isEmpty }
            let fixed = (multi ? CGFloat(list.count) * stripH : 0)
                + CGFloat(open.count - grids.count) * noteH
                + CGFloat(max(0, open.count - 1)) * splitH
            let share = max(minH, (geo.size.height - fixed) / CGFloat(max(1, grids.count)))
            ScrollView(.vertical) {
                VStack(spacing: 0) {
                    ForEach(list.indices, id: \.self) { i in
                        if multi { strip(i, list[i].result) }
                        if !collapsed.contains(i) {
                            resultBody(i, list[i].result)
                                .frame(height: list[i].result.columns.isEmpty ? noteH : (heights[i] ?? share))
                            if multi, i != open.last { splitter(i, current: heights[i] ?? share, grid: !list[i].result.columns.isEmpty) }
                        }
                    }
                }
                .frame(minHeight: multi ? 0 : geo.size.height, alignment: .top)
            }
            .scrollDisabled(!multi)
        }
    }

    private func strip(_ i: Int, _ r: QueryResult) -> some View {
        let active = i == ws.resultIndex
        let folded = collapsed.contains(i)
        return HStack(spacing: 6) {
            Button {
                withAnimation(.djieSnappy) { if folded { collapsed.remove(i) } else { collapsed.insert(i) } }
            } label: {
                Image(systemName: folded ? "chevron.right" : "chevron.down").font(.system(size: 8, weight: .bold)).frame(width: 14, height: stripH)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain).foregroundStyle(.secondary)
            .help(folded ? L("Buka hasil ini") : L("Lipat hasil ini"))
            Text(L("Hasil {}", i + 1)).font(.system(size: 11, weight: .semibold))
                .foregroundStyle(active ? AnyShapeStyle(Theme.accent) : AnyShapeStyle(.secondary))
            Text("· " + dbResultSummary(r)).font(.system(size: 10.5)).foregroundStyle(.tertiary)
            Spacer()
            if !r.columns.isEmpty {
                Button { ws.exportCSV(r, name: (ws.selectedTable?.name ?? L("hasil")) + "-\(i + 1)") } label: {
                    Image(systemName: "square.and.arrow.down").font(.system(size: 10)).frame(width: 18, height: stripH).contentShape(Rectangle())
                }
                .buttonStyle(.plain).foregroundStyle(.secondary)
                .help(L("Ekspor CSV hasil ini"))
            }
        }
        .padding(.horizontal, 6)
        .frame(height: stripH)
        .background(Theme.panel)
        .overlay(alignment: .leading) { if active { Rectangle().fill(Theme.accent).frame(width: 2) } }
        .contentShape(Rectangle())
        .onTapGesture { ws.resultIndex = i }
    }

    @ViewBuilder private func resultBody(_ i: Int, _ r: QueryResult) -> some View {
        if r.columns.isEmpty {
            HStack {
                Text(dbResultSummary(r)).font(.system(size: 12, weight: .medium)).foregroundStyle(.secondary)
                Spacer()
            }
            .padding(.horizontal, 12)
            .frame(maxHeight: .infinity)
            .background(Theme.bg)
        } else {
            ResultGrid(result: r, onActivate: { ws.resultIndex = i })
                .id("r\(i)-\(r.columns.count)-\(r.rows.count)-\(r.elapsedMs)")
        }
    }

    private func splitter(_ i: Int, current: CGFloat, grid: Bool) -> some View {
        Rectangle()
            .fill(Theme.ink.opacity(0.1))
            .frame(height: 1)
            .frame(maxWidth: .infinity, minHeight: splitH, maxHeight: splitH)
            .background(Theme.panel)
            .contentShape(Rectangle())
            .onHover { inside in
                guard grid else { return }
                if inside { NSCursor.resizeUpDown.push() } else { NSCursor.pop() }
            }
            .gesture(
                DragGesture(minimumDistance: 1)
                    .onChanged { v in
                        guard grid else { return }
                        if dragStart == nil { dragStart = current }
                        heights[i] = max(minH, (dragStart ?? current) + v.translation.height)
                    }
                    .onEnded { _ in dragStart = nil }
            )
    }
}

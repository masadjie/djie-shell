import SwiftUI
import WidgetKit

// MARK: - Warna mengikuti gaya tema app

struct Look {
    let accent, up, bg: Color
    static let bad = Color(red: 0.94, green: 0.38, blue: 0.43)
    static let warn = Color(red: 0.95, green: 0.65, blue: 0.35)
    static let good = Color(red: 0.29, green: 0.80, blue: 0.50)

    init(style: String, dark: Bool) {
        switch style {
        case "elegant":
            accent = dark ? hex(0xC8A46A) : hex(0x9A7638); up = dark ? hex(0x9FB3A5) : hex(0x5E7A68); bg = dark ? hex(0x1A1917) : hex(0xFFFDF9)
        case "aurora":
            accent = dark ? hex(0x3FD0B4) : hex(0x139C82); up = hex(0x9D7CF2); bg = dark ? hex(0x0F131A) : hex(0xFBFCFD)
        default:
            accent = dark ? hex(0x3FD0B4) : hex(0x139C82); up = hex(0x5B9CF5); bg = dark ? hex(0x1C1C1F) : .white
        }
    }
    static func level(_ f: Double, _ normal: Color) -> Color { f >= 0.9 ? bad : f >= 0.75 ? warn : normal }
}

private func hex(_ v: UInt32) -> Color { Color(red: Double(v >> 16 & 255) / 255, green: Double(v >> 8 & 255) / 255, blue: Double(v & 255) / 255) }

private struct LookKey: EnvironmentKey { static let defaultValue = Look(style: "calm", dark: true) }
extension EnvironmentValues { var look: Look { get { self[LookKey.self] } set { self[LookKey.self] = newValue } } }

/// Latar + keadaan tanpa data (terkunci, app tertutup, belum ada server).
struct Frame<Content: View>: View {
    let entry: Entry
    @ViewBuilder var content: (WidgetSnapshot) -> Content
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        let look = Look(style: entry.snapshot?.style ?? "calm", dark: scheme == .dark)
        Group {
            if let s = entry.snapshot, s.status == .live, !entry.stale {
                if s.servers.isEmpty { Message(.empty) } else { content(s) }
            } else {
                Message(entry.snapshot?.status == .locked ? .locked : .closed)
            }
        }
        .environment(\.look, look)
        .containerBackground(look.bg, for: .widget)
    }
}

struct Message: View {
    enum Kind { case locked, closed, empty, missing }
    let kind: Kind
    init(_ k: Kind) { kind = k }
    @Environment(\.look) private var look

    var body: some View {
        let (icon, title, text): (String, String, String) = switch kind {
        case .locked: ("lock.fill", W("Vault terkunci"), W("Buka kunci Djie Shell untuk melihat server."))
        case .closed: ("terminal.fill", W("Djie Shell tertutup"), W("Klik untuk membuka dan mulai memantau."))
        case .empty: ("server.rack", W("Belum ada server"), W("Tambahkan host di Djie Shell."))
        case .missing: ("questionmark.circle", W("Server tidak ditemukan"), W("Klik kanan widget untuk memilih server lain."))
        }
        VStack(alignment: .leading, spacing: 5) {
            Image(systemName: icon).font(.system(size: 20, weight: .semibold)).foregroundStyle(look.accent).widgetAccentable()
            Spacer(minLength: 0)
            Text(title).font(.system(size: 13, weight: .semibold))
            Text(text).font(.system(size: 11)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
    }
}

// MARK: - Bagian kecil

/// `short` untuk baris sempit: "2,4M" alih-alih "2,4 MB/s".
func rate(_ b: Double, short: Bool = false) -> String {
    let u = short ? ["B", "K", "M", "G"] : [" B/s", " KB/s", " MB/s", " GB/s"]
    var v = max(0, b), i = 0
    while v >= 1000, i < 3 { v /= 1000; i += 1 }
    return v.formatted(.number.precision(.fractionLength(i > 0 && v < 10 ? 1 : 0))) + u[i]
}
private func percent(_ f: Double) -> String { "\(Int((min(1, max(0, f)) * 100).rounded()))%" }

private struct Dot: View {
    let server: WidgetSnapshot.Server
    var body: some View {
        Circle().fill(server.state == .connecting ? Color.secondary : server.state == .offline ? Look.bad : server.level == 2 ? Look.bad : server.level == 1 ? Look.warn : Look.good)
            .frame(width: 7, height: 7)
    }
}

private struct Traffic: View {
    let server: WidgetSnapshot.Server
    var size: CGFloat = 11
    var short = false
    @Environment(\.look) private var look
    var body: some View {
        HStack(spacing: size * 0.8) {
            item("arrow.down", server.rx, look.accent)
            item("arrow.up", server.tx, look.up)
        }
        .font(.system(size: size, weight: .medium).monospacedDigit())
        .lineLimit(1).minimumScaleFactor(0.7)
    }
    private func item(_ icon: String, _ v: Double, _ c: Color) -> some View {
        HStack(spacing: 3) {
            Image(systemName: icon).font(.system(size: size * 0.82, weight: .bold)).foregroundStyle(c).widgetAccentable()
            Text(verbatim: rate(v, short: short)).contentTransition(.numericText()).frame(width: short ? 34 : nil, alignment: .leading)
        }
    }
}

private struct Bar: View {
    let label: String
    let value: Double
    @Environment(\.look) private var look
    var body: some View {
        HStack(spacing: 7) {
            Text(verbatim: label).foregroundStyle(.secondary).frame(width: 29, alignment: .leading)
            GeometryReader { g in
                ZStack(alignment: .leading) {
                    Capsule().fill(.primary.opacity(0.1))
                    Capsule().fill(Look.level(value, look.accent)).frame(width: max(4, g.size.width * min(1, max(0, value)))).widgetAccentable()
                }
            }
            .frame(height: 5)
            Text(verbatim: percent(value)).contentTransition(.numericText()).monospacedDigit().frame(width: 33, alignment: .trailing)
        }
        .font(.system(size: 11, weight: .medium))
    }
}

/// Grafik trafik: unduh terisi, unggah sebagai garis, skala bersama.
private struct TrafficChart: View {
    let rx: [Double]
    let tx: [Double]
    @Environment(\.look) private var look
    var body: some View {
        // Minimal 10 KB/s supaya derau kecil tidak terlihat seperti lonjakan
        let top = max(10_000, (rx + tx).max() ?? 0) * 1.08
        ZStack {
            Line(values: rx, top: top, closed: true).fill(look.accent.opacity(0.2))
            Line(values: rx, top: top).stroke(look.accent, style: .init(lineWidth: 1.6, lineJoin: .round)).widgetAccentable()
            Line(values: tx, top: top).stroke(look.up, style: .init(lineWidth: 1.4, lineJoin: .round))
        }
    }
}

private struct Line: Shape {
    let values: [Double]
    let top: Double
    var closed = false
    func path(in r: CGRect) -> Path {
        guard values.count > 1 else { return Path() }
        let pts = values.enumerated().map { i, v in
            CGPoint(x: r.minX + r.width * CGFloat(i) / CGFloat(values.count - 1), y: r.maxY - r.height * CGFloat(min(1, max(0, v / top))))
        }
        var p = Path()
        p.addLines(pts)
        if closed { p.addLine(to: CGPoint(x: r.maxX, y: r.maxY)); p.addLine(to: CGPoint(x: r.minX, y: r.maxY)); p.closeSubpath() }
        return p
    }
}

private struct Updated: View {
    let date: Date
    var body: some View {
        Text(date, format: .dateTime.hour().minute()).font(.system(size: 10).monospacedDigit()).foregroundStyle(.tertiary)
    }
}

// MARK: - Satu server

struct ServerView: View {
    let server: WidgetSnapshot.Server
    let updated: Date
    @Environment(\.widgetFamily) private var family

    var body: some View {
        if server.state != .online {
            waiting
        } else if family == .systemSmall {
            VStack(alignment: .leading, spacing: 0) {
                header
                TrafficChart(rx: server.rxHistory, tx: server.txHistory).padding(.vertical, 7)
                Traffic(server: server, size: 10.5).padding(.bottom, 8)
                VStack(spacing: 4) { Bar(label: "CPU", value: server.cpu); Bar(label: "RAM", value: server.mem) }
            }
        } else {
            VStack(alignment: .leading, spacing: 9) {
                HStack { header; Spacer(); Updated(date: updated) }
                HStack(spacing: 18) {
                    VStack(alignment: .leading, spacing: 8) {
                        TrafficChart(rx: server.rxHistory, tx: server.txHistory)
                        Traffic(server: server, size: 12)
                    }
                    VStack(spacing: 10) {
                        Bar(label: "CPU", value: server.cpu)
                        Bar(label: "RAM", value: server.mem)
                        Bar(label: "Disk", value: server.disk)
                    }
                }
            }
        }
    }

    private var header: some View {
        HStack(spacing: 6) {
            Dot(server: server)
            Text(verbatim: server.name).font(.system(size: 13, weight: .semibold)).lineLimit(1)
        }
    }

    private var waiting: some View {
        VStack(alignment: .leading, spacing: 4) {
            header
            Spacer(minLength: 0)
            Text(server.state == .offline ? W("Offline") : W("Menghubungkan…"))
                .font(.system(size: 22, weight: .bold)).foregroundStyle(server.state == .offline ? Look.bad : .primary).minimumScaleFactor(0.6).lineLimit(1)
            if server.state == .offline { Text(W("Tidak bisa dihubungi")).font(.system(size: 11)).foregroundStyle(.secondary) }
            Updated(date: updated)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }
}

// MARK: - Semua server

struct FleetView: View {
    let snapshot: WidgetSnapshot
    @Environment(\.widgetFamily) private var family
    @Environment(\.look) private var look

    var body: some View {
        let all = snapshot.servers
        let online = all.filter { $0.state == .online }
        let rows = family == .systemLarge ? 8 : 3
        // Yang bermasalah naik ke atas, sisanya sesuai urutan host
        let sorted = all.enumerated().sorted { ($0.element.level, -$0.offset) > ($1.element.level, -$1.offset) }.map(\.element)
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 6) {
                Text(verbatim: "\(online.count)/\(all.count)").font(.system(size: 13, weight: .bold).monospacedDigit())
                    .foregroundStyle(all.contains { $0.state == .offline } ? Look.bad : look.accent).widgetAccentable()
                Text(W("Online")).font(.system(size: 13, weight: .semibold))
                Spacer()
                if all.count > rows { Text(verbatim: "+\(all.count - rows)").font(.system(size: 10)).foregroundStyle(.tertiary) }
                Updated(date: snapshot.updated)
            }
            .padding(.bottom, family == .systemLarge ? 0 : 7)
            if family == .systemLarge {
                TrafficChart(rx: total(online.map(\.rxHistory)), tx: total(online.map(\.txHistory))).frame(height: 58).padding(.top, 10)
                HStack {
                    Text(W("Total trafik")).font(.system(size: 11)).foregroundStyle(.secondary)
                    Spacer()
                    Traffic(server: .init(id: "", name: "", color: "", state: .online, rx: online.map(\.rx).reduce(0, +), tx: online.map(\.tx).reduce(0, +))).fixedSize()
                }
                .padding(.vertical, 6)
            }
            ForEach(sorted.prefix(rows)) { s in
                Divider().opacity(0.6)
                row(s).frame(maxHeight: family == .systemLarge ? 34 : .infinity)
            }
            if family == .systemLarge { Spacer(minLength: 0) }
        }
    }

    private func row(_ s: WidgetSnapshot.Server) -> some View {
        HStack(spacing: 7) {
            Dot(server: s)
            Text(verbatim: s.name).font(.system(size: 12, weight: .medium)).lineLimit(1)
            Spacer(minLength: 4)
            if s.state == .online {
                Traffic(server: s, size: 10.5, short: true).fixedSize()
                metric("CPU", s.cpu)
                metric("RAM", s.mem)
            } else {
                Text(s.state == .offline ? W("Offline") : W("Menghubungkan…")).font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(s.state == .offline ? Look.bad : .secondary)
            }
        }
    }

    private func metric(_ label: String, _ v: Double) -> some View {
        HStack(spacing: 3) {
            Text(verbatim: label).font(.system(size: 9, weight: .medium)).foregroundStyle(.tertiary)
            Text(verbatim: percent(v)).contentTransition(.numericText()).font(.system(size: 11, weight: .semibold).monospacedDigit()).foregroundStyle(Look.level(v, .primary))
        }
        .frame(width: 52, alignment: .trailing)
    }

    /// Jumlahkan riwayat semua server, disejajarkan dari sampel terbaru.
    private func total(_ lists: [[Double]]) -> [Double] {
        let n = lists.map(\.count).max() ?? 0
        var out = [Double](repeating: 0, count: n)
        for l in lists { for (i, v) in l.enumerated() { out[n - l.count + i] += v } }
        return out
    }
}

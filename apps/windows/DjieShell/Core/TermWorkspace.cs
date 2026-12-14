using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Foundation;

namespace DjieShell;

/// <summary>Arah pembagian: Columns = berdampingan kiri–kanan (pemisah tegak), Rows = bertumpuk atas–bawah.</summary>
internal enum SplitAxis { Columns, Rows }

/// <summary>Tempat sesi dijatuhkan pada panel: tepi = bagi panel itu, tengah = tukar isi.</summary>
internal enum DockZone { Left, Right, Top, Bottom, Center }

/// <summary>Tata letak cepat untuk Workspace.</summary>
internal enum WsPreset { One, TwoColumns, TwoRows, Grid2x2, ThreeColumns }

/// <summary>Simpul pohon pembagian: satu panel, atau pembagian dua bagian.</summary>
internal abstract class WsNode
{
    public WsSplit? Parent { get; set; }
}

/// <summary>Satu panel: berisi satu sesi terminal, atau kosong (pemilih host).</summary>
internal sealed class WsPane : WsNode
{
    public Guid Id { get; } = Guid.NewGuid();
    public Guid? SessionId { get; set; }
}

/// <summary>Pembagian dua bagian; <see cref="Ratio"/> = porsi bagian pertama (kiri / atas).</summary>
internal sealed class WsSplit(SplitAxis axis, WsNode a, WsNode b, double ratio = 0.5) : WsNode
{
    public SplitAxis Axis { get; } = axis;
    public double Ratio { get; set; } = ratio;
    public WsNode A { get; set; } = a;
    public WsNode B { get; set; } = b;
}

/// <summary>
/// Workspace terminal: beberapa sesi (SSH / shell lokal) dalam satu tab, ditata sebagai pohon pembagian
/// tanpa batas jumlah panel. Sesinya tetap milik <see cref="AppModel.Sessions"/> — Workspace hanya menyimpan
/// di panel mana tiap sesi tampil, sehingga sesi tetap hidup saat dipindah antar panel atau keluar menjadi tab.
/// </summary>
internal sealed class TermWorkspace
{
    /// <summary>Lebar & tinggi minimal satu panel (termasuk header).</summary>
    public const double MinPane = 200;
    /// <summary>Lebar celah pemisah antar panel.</summary>
    public const double Gap = 6;

    public Guid Id { get; } = Guid.NewGuid();
    public string Name { get; set; }
    public WsNode Root { get; private set; }
    public Guid FocusedPaneId { get; set; }
    /// <summary>Panel yang sedang memenuhi workspace (null = tata letak normal).</summary>
    public Guid? MaximizedPaneId { get; set; }
    /// <summary>Ketikan di satu panel dikirim ke panel lain di workspace ini.</summary>
    public bool Broadcast { get; set; }
    /// <summary>true = semua panel ikut broadcast; false = hanya <see cref="BroadcastPanes"/>.</summary>
    public bool BroadcastAll { get; set; } = true;
    /// <summary>Panel terpilih yang ikut broadcast (mode "Panel terpilih").</summary>
    public HashSet<Guid> BroadcastPanes { get; } = [];
    /// <summary>Id workspace tersimpan asal / tujuan simpan (null = belum pernah disimpan).</summary>
    public string? SavedId { get; set; }

    /// <summary>Panel ini ikut broadcast (mengirim & menerima ketikan)?</summary>
    public bool InBroadcast(WsPane p) => Broadcast && p.SessionId != null && (BroadcastAll || BroadcastPanes.Contains(p.Id));
    /// <summary>Sesi semua panel yang ikut broadcast.</summary>
    public List<Guid> BroadcastSessions => Panes().Where(InBroadcast).Select(p => p.SessionId!.Value).ToList();

    public TermWorkspace(string name, WsNode? root = null)
    {
        Name = name;
        Root = root ?? new WsPane();
        Root.Parent = null;
        FocusedPaneId = Panes().First().Id;
    }

    // MARK: Pencarian

    /// <summary>Semua panel urut tampilan (kiri ke kanan, atas ke bawah).</summary>
    public List<WsPane> Panes()
    {
        var list = new List<WsPane>();
        void Walk(WsNode n)
        {
            if (n is WsPane p) list.Add(p);
            else if (n is WsSplit s) { Walk(s.A); Walk(s.B); }
        }
        Walk(Root);
        return list;
    }

    public WsPane? Pane(Guid id) => Panes().FirstOrDefault(p => p.Id == id);
    public WsPane? PaneOf(Guid sessionId) => Panes().FirstOrDefault(p => p.SessionId == sessionId);
    public WsPane Focused => Pane(FocusedPaneId) ?? Panes().First();
    public IEnumerable<Guid> SessionIds => Panes().Where(p => p.SessionId != null).Select(p => p.SessionId!.Value);
    public bool Contains(Guid sessionId) => PaneOf(sessionId) != null;

    // MARK: Ubah pohon

    /// <summary>Bagi panel: panel baru (opsional berisi sesi) di kanan/bawah (<paramref name="after"/>) atau kiri/atas.</summary>
    public WsPane Split(WsPane target, SplitAxis axis, bool after = true, Guid? session = null)
    {
        var fresh = new WsPane { SessionId = session };
        var parent = target.Parent;
        var split = after ? new WsSplit(axis, target, fresh) : new WsSplit(axis, fresh, target);
        Replace(parent, target, split);
        split.A.Parent = split; split.B.Parent = split;
        return fresh;
    }

    /// <summary>Hapus panel; saudaranya mengambil tempatnya. Panel terakhir diganti panel kosong.</summary>
    public void Remove(WsPane pane)
    {
        if (MaximizedPaneId == pane.Id) MaximizedPaneId = null;
        if (pane.Parent is not { } parent)
        {
            Root = new WsPane();
            FocusedPaneId = ((WsPane)Root).Id;
            return;
        }
        var sibling = parent.A == pane ? parent.B : parent.A;
        Replace(parent.Parent, parent, sibling);
        if (FocusedPaneId == pane.Id) FocusedPaneId = NearestPane(sibling).Id;
    }

    /// <summary>Tukar isi dua panel.</summary>
    public static void Swap(WsPane a, WsPane b) => (a.SessionId, b.SessionId) = (b.SessionId, a.SessionId);

    private void Replace(WsSplit? parent, WsNode old, WsNode with)
    {
        with.Parent = parent;
        if (parent == null) Root = with;
        else if (parent.A == old) parent.A = with;
        else parent.B = with;
    }

    private static WsPane NearestPane(WsNode n)
    {
        while (n is WsSplit s) n = s.A;
        return (WsPane)n;
    }

    /// <summary>Terapkan preset: sesi yang ada mengisi panel baru berurutan. Sesi yang tidak kebagian panel dikembalikan
    /// (pemanggil menjadikannya tab biasa — tidak diputus).</summary>
    public List<Guid> ApplyPreset(WsPreset preset)
    {
        var sessions = Panes().Where(p => p.SessionId != null).OrderBy(p => p.Id == FocusedPaneId ? 0 : 1).Select(p => p.SessionId!.Value).ToList();
        Root = Build(preset);
        Root.Parent = null;
        var panes = Panes();
        for (int i = 0; i < panes.Count && i < sessions.Count; i++) panes[i].SessionId = sessions[i];
        FocusedPaneId = panes[0].Id;
        MaximizedPaneId = null;
        return sessions.Skip(panes.Count).ToList();
    }

    public static WsNode Build(WsPreset preset) => preset switch
    {
        WsPreset.TwoColumns => Grid(1, 2),
        WsPreset.TwoRows => Grid(2, 1),
        WsPreset.Grid2x2 => Grid(2, 2),
        WsPreset.ThreeColumns => Grid(1, 3),
        _ => new WsPane(),
    };

    /// <summary>Kisi rows × cols panel berukuran sama (dibangun dari pembagian dua bagian).</summary>
    public static WsNode Grid(int rows, int cols, int? total = null)
    {
        var n = total ?? rows * cols;
        var rowNodes = new List<WsNode>();
        for (int r = 0; r < rows && n > 0; r++)
        {
            var k = Math.Min(cols, n);
            n -= k;
            rowNodes.Add(Chain(SplitAxis.Columns, Enumerable.Range(0, k).Select(_ => (WsNode)new WsPane()).ToList()));
        }
        return Chain(SplitAxis.Rows, rowNodes);
    }

    /// <summary>Kisi untuk n panel: sampai 3 berdampingan, lebih dari itu mendekati persegi.</summary>
    public static WsNode GridFor(int n)
    {
        if (n <= 3) return Grid(1, Math.Max(1, n));
        var cols = (int)Math.Ceiling(Math.Sqrt(n));
        return Grid((int)Math.Ceiling(n / (double)cols), cols, n);
    }

    /// <summary>Rantai pembagian dengan porsi sama: [a, b, c] → a | (b | c) dengan rasio 1/3 lalu 1/2.</summary>
    private static WsNode Chain(SplitAxis axis, List<WsNode> items)
    {
        if (items.Count == 1) return items[0];
        var rest = Chain(axis, items.Skip(1).ToList());
        var s = new WsSplit(axis, items[0], rest, 1.0 / items.Count);
        s.A.Parent = s; s.B.Parent = s;
        return s;
    }

    // MARK: Ukuran

    /// <summary>Lebar/tinggi minimal subpohon supaya tiap panel tetap ≥ <see cref="MinPane"/>.</summary>
    public static double MinSize(WsNode n, SplitAxis along) => n switch
    {
        WsSplit s when s.Axis == along => MinSize(s.A, along) + Gap + MinSize(s.B, along),
        WsSplit s => Math.Max(MinSize(s.A, along), MinSize(s.B, along)),
        _ => MinPane,
    };

    /// <summary>Panjang bagian pertama sebuah pembagian di ruang <paramref name="length"/>, dijaga ukuran minimal kedua sisi.
    /// Bila ruang tidak cukup, dibagi sebanding dengan kebutuhan minimal masing-masing.</summary>
    public static double FirstLength(WsSplit s, double length, double? ratio = null)
    {
        var avail = Math.Max(0, length - Gap);
        double minA = MinSize(s.A, s.Axis), minB = MinSize(s.B, s.Axis);
        if (avail < minA + minB) return avail * minA / (minA + minB);
        return Math.Clamp(avail * (ratio ?? s.Ratio), minA, avail - minB);
    }

    /// <summary>Hasil tata letak: kotak tiap panel, kotak pemisah beserta area pembagiannya.</summary>
    public sealed record Layout(Dictionary<WsPane, Rect> Panes, List<(WsSplit Split, Rect Bar, Rect Area)> Splitters);

    public Layout Arrange(Rect area)
    {
        var panes = new Dictionary<WsPane, Rect>();
        var bars = new List<(WsSplit, Rect, Rect)>();
        if (MaximizedPaneId is { } max && Pane(max) is { } mp)
        {
            panes[mp] = area;
            return new Layout(panes, bars);
        }
        void Walk(WsNode n, Rect r)
        {
            if (n is WsPane p) { panes[p] = r; return; }
            var s = (WsSplit)n;
            if (s.Axis == SplitAxis.Columns)
            {
                var a = FirstLength(s, r.Width);
                Walk(s.A, new Rect(r.X, r.Y, a, r.Height));
                bars.Add((s, new Rect(r.X + a, r.Y, Gap, r.Height), r));
                Walk(s.B, new Rect(r.X + a + Gap, r.Y, Math.Max(0, r.Width - a - Gap), r.Height));
            }
            else
            {
                var a = FirstLength(s, r.Height);
                Walk(s.A, new Rect(r.X, r.Y, r.Width, a));
                bars.Add((s, new Rect(r.X, r.Y + a, r.Width, Gap), r));
                Walk(s.B, new Rect(r.X, r.Y + a + Gap, r.Width, Math.Max(0, r.Height - a - Gap)));
            }
        }
        Walk(Root, area);
        return new Layout(panes, bars);
    }

    /// <summary>Rasio baru saat pemisah diseret ke posisi <paramref name="pos"/> (koordinat yang sama dengan area).</summary>
    public static double RatioAt(WsSplit s, Rect area, double pos)
    {
        var start = s.Axis == SplitAxis.Columns ? area.X : area.Y;
        var length = s.Axis == SplitAxis.Columns ? area.Width : area.Height;
        var avail = Math.Max(1, length - Gap);
        var first = FirstLength(s, length, (pos - start - Gap / 2) / avail);
        return first / avail;
    }

    /// <summary>Panel tetangga terdekat ke arah tertentu ("Left", "Right", "Up", "Down") — untuk Alt+panah.</summary>
    public WsPane? Neighbour(WsPane from, string dir)
    {
        var saved = MaximizedPaneId;
        MaximizedPaneId = null;
        var rects = Arrange(new Rect(0, 0, 1600, 1000)).Panes;
        MaximizedPaneId = saved;
        if (!rects.TryGetValue(from, out var c)) return null;
        WsPane? best = null;
        var bestScore = double.MaxValue;
        foreach (var (p, r) in rects)
        {
            if (p == from) continue;
            double gap, off;
            switch (dir)
            {
                case "Left": if (r.Right > c.Left + 1) continue; gap = c.Left - r.Right; off = Overlap(c.Top, c.Bottom, r.Top, r.Bottom); break;
                case "Right": if (r.Left < c.Right - 1) continue; gap = r.Left - c.Right; off = Overlap(c.Top, c.Bottom, r.Top, r.Bottom); break;
                case "Up": if (r.Bottom > c.Top + 1) continue; gap = c.Top - r.Bottom; off = Overlap(c.Left, c.Right, r.Left, r.Right); break;
                case "Down": if (r.Top < c.Bottom - 1) continue; gap = r.Top - c.Bottom; off = Overlap(c.Left, c.Right, r.Left, r.Right); break;
                default: return null;
            }
            // Panel yang bersebelahan langsung (tumpang-tindih di sumbu lain) diutamakan
            var score = gap + (off > 0 ? 0 : 10000) - off * 0.01;
            if (score < bestScore) { bestScore = score; best = p; }
        }
        return best;

        static double Overlap(double a1, double a2, double b1, double b2) => Math.Min(a2, b2) - Math.Max(a1, b1);
    }

    /// <summary>Cukup ruang untuk membagi panel ini dua (masing-masing ≥ ukuran minimal)?</summary>
    public static bool CanSplit(Rect paneRect, SplitAxis axis) =>
        (axis == SplitAxis.Columns ? paneRect.Width : paneRect.Height) >= MinPane * 2 + Gap;
}

/// <summary>Bentuk simpanan satu simpul: pembagian (Split = "columns"/"rows") atau panel (Host / Shell, keduanya null = kosong).
/// Hanya tata letak & referensi host — tanpa password atau isi terminal.</summary>
internal sealed class SavedNode
{
    public string? Split { get; set; }
    public double Ratio { get; set; } = 0.5;
    public SavedNode? A { get; set; }
    public SavedNode? B { get; set; }
    public string? Host { get; set; }
    public string? Shell { get; set; }
}

internal sealed class SavedWorkspace
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public long SavedAt { get; set; }
    public SavedNode Root { get; set; } = new();

    /// <summary>Jumlah panel berisi host / shell (= sesi yang akan disambungkan saat dibuka).</summary>
    public int SessionCount => Count(Root);
    public int PaneCount => Panes(Root);
    private static int Count(SavedNode? n) => n == null ? 0 : n.Split != null ? Count(n.A) + Count(n.B) : n.Host != null || n.Shell != null ? 1 : 0;
    private static int Panes(SavedNode? n) => n == null ? 0 : n.Split != null ? Panes(n.A) + Panes(n.B) : 1;
}

/// <summary>Workspace tersimpan — JSON di pengaturan lokal (kunci <see cref="Settings.SavedWorkspaces"/>).</summary>
internal static class WorkspaceStore
{
    public static List<SavedWorkspace> Load()
    {
        try { return System.Text.Json.JsonSerializer.Deserialize<List<SavedWorkspace>>(Settings.Str(Settings.SavedWorkspaces) ?? "[]") ?? []; }
        catch { return []; }
    }

    public static void Store(List<SavedWorkspace> list) =>
        Settings.Set(Settings.SavedWorkspaces, System.Text.Json.JsonSerializer.Serialize(list));
}

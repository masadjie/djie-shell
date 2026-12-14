using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using uniffi.djie_core;
using Windows.Foundation;

namespace DjieShell.Views;

/// <summary>
/// Area terminal: tab biasa (satu terminal penuh) atau Workspace (pohon panel terbagi).
/// WebView2 tiap sesi tidak pernah dipindah induknya — semua tetap anak <see cref="_terminals"/>; panel workspace
/// hanya mengatur posisi & ukurannya. Karena itu sesi tetap hidup saat berpindah panel, keluar jadi tab, atau sebaliknya.
/// WebView2 yang tidak terlihat (tab lain, workspace lain, panel tertutup panel maksimal) di-Collapse sehingga
/// WebView2 berhenti merender.
/// </summary>
internal sealed partial class ShellPage
{
    private const double PaneHeaderHeight = 28;
    private const double WorkspacePad = 4;

    private sealed class PaneChrome
    {
        public required Border Header;
        public required Border Frame;
        public Guid? SessionId;
        public FrameworkElement? Picker;
        public TextBox? Search;
    }

    private readonly List<UIElement> _splitChrome = [];
    private readonly Dictionary<Guid, PaneChrome> _paneChrome = [];
    private readonly Dictionary<WsSplit, SplitterBar> _splitters = [];
    private TermWorkspace? _shownWs;
    /// <summary>Bar peringatan broadcast di atas panel (null = broadcast mati).</summary>
    private Border? _bcBanner;
    private const double BannerHeight = 32;
    private TermWorkspace.Layout? _layout;

    /// <summary>Tampilkan tab aktif penuh, atau panel-panel workspace yang aktif.</summary>
    private void SyncTerminals()
    {
        foreach (var s in M.Sessions)
            if (!_terminals.Children.Contains(s.View)) _terminals.Children.Add(s.View);
        foreach (var v in _terminals.Children.OfType<WebView2>().ToList())
            if (!M.Sessions.Any(s => s.View == v)) _terminals.Children.Remove(v);
        foreach (var c in _splitChrome) _terminals.Children.Remove(c);
        _splitChrome.Clear();
        _paneChrome.Clear();
        _splitters.Clear();
        _terminals.ColumnDefinitions.Clear();
        _terminals.RowDefinitions.Clear();
        _terminals.ColumnSpacing = _terminals.RowSpacing = 0;

        var ws = M.ActiveWorkspace;
        _shownWs = ws;
        _layout = null;
        foreach (var s in M.Sessions)
        {
            if (ws != null && ws.Contains(s.Id)) continue; // diatur LayoutWorkspace
            Fill(s.View);
            s.View.Visibility = ws == null && s.Id == M.ActiveSessionId ? Visibility.Visible : Visibility.Collapsed;
        }
        if (ws != null) BuildWorkspaceChrome(ws);
        LayoutWorkspace();
        _terminals.Visibility = M.HomeShown ? Visibility.Collapsed : Visibility.Visible;

        if (M.ActiveSession is { } active) active.Focus();
        else if (ws != null && _paneChrome.TryGetValue(ws.FocusedPaneId, out var pc) && pc.Search is { } search)
            DispatcherQueue.TryEnqueue(() => search.Focus(FocusState.Programmatic));
    }

    private void BuildWorkspaceChrome(TermWorkspace ws)
    {
        foreach (var p in ws.Panes())
        {
            var c = new PaneChrome
            {
                Header = new Border { Height = PaneHeaderHeight, CornerRadius = new CornerRadius(4, 4, 0, 0) },
                Frame = new Border { IsHitTestVisible = false, CornerRadius = new CornerRadius(4) },
                SessionId = p.SessionId,
            };
            FillHeader(ws, p, c);
            AddChrome(c.Header);
            // Header = pegangan seret: ke panel lain (pindah / tukar) atau ke strip tab (jadi tab biasa)
            var pane = p;
            WireDrag(c.Header, () => pane.SessionId is { } sid && M.SessionById(sid) is { } ss
                ? new DragState { SessionId = sid, Title = ss.Title, FromWs = ws, FromPane = pane } : null);
            if (p.SessionId != null) ToolTipService.SetToolTip(c.Header, L.T("Seret ke panel lain untuk memindah, atau ke strip tab untuk menjadikannya tab"));
            if (p.SessionId == null)
            {
                var (picker, search) = HostPicker(ws, p);
                c.Picker = picker;
                c.Search = search;
                AddChrome(picker);
            }
            _paneChrome[p.Id] = c;
        }
        // Bingkai di atas terminal (tidak menangkap klik)
        foreach (var c in _paneChrome.Values) AddChrome(c.Frame);

        void Walk(WsNode n)
        {
            if (n is not WsSplit s) return;
            var bar = new SplitterBar(s.Axis);
            WireSplitter(bar, s);
            _splitters[s] = bar;
            AddChrome(bar);
            Walk(s.A); Walk(s.B);
        }
        Walk(ws.Root);

        _bcBanner = null;
        if (ws.Broadcast)
        {
            var names = ws.Panes().Where(ws.InBroadcast).Select(x => M.SessionById(x.SessionId!.Value)?.Title).OfType<string>().ToList();
            var ink = Theme.Brush("#000000", 0.85);
            var message = L.T("BROADCAST AKTIF — ketikan dikirim ke {} panel: {}. Pastikan servernya benar sebelum menekan Enter.", names.Count, string.Join(", ", names));
            var text = Ui.Text(message, 12, FontWeights.SemiBold, ink).With(t => { t.TextTrimming = TextTrimming.CharacterEllipsis; t.VerticalAlignment = VerticalAlignment.Center; });
            ToolTipService.SetToolTip(text, message);
            Button Opt(string label, bool on, Action a)
            {
                var b = Ui.Plain(Ui.Text(label, 11.5, on ? FontWeights.Bold : FontWeights.Medium, ink), a, new Thickness(9, 2, 9, 3));
                b.Background = on ? Theme.Brush("#000000", 0.2) : new SolidColorBrush(Colors.Transparent);
                b.CornerRadius = new CornerRadius(6);
                b.VerticalAlignment = VerticalAlignment.Center;
                return b;
            }
            var all = Opt(L.T("Semua panel"), ws.BroadcastAll, () => M.SetBroadcast(ws, true, true));
            var picked = Opt(L.T("Panel terpilih"), !ws.BroadcastAll, () => M.SetBroadcast(ws, true, false));
            ToolTipService.SetToolTip(picked, L.T("Pilih panel lewat tombol broadcast di header tiap panel"));
            var off = Opt(L.T("Matikan"), false, () => M.SetBroadcast(ws, false, ws.BroadcastAll));
            var row = Ui.Columns("Auto,*,Auto,Auto,Auto", 8, Ui.Icon(G.Warning, 13, ink), text, all, picked, off);
            row.VerticalAlignment = VerticalAlignment.Stretch;
            _bcBanner = new Border { Background = Theme.Brush(Theme.Orange), CornerRadius = new CornerRadius(5), Padding = new Thickness(10, 0, 6, 0), Child = row };
            AddChrome(_bcBanner);
        }
    }

    private void AddChrome(FrameworkElement e)
    {
        _terminals.Children.Add(e);
        _splitChrome.Add(e);
    }

    /// <summary>Posisikan panel, terminal, pemisah sesuai ukuran area sekarang (tanpa membangun ulang).</summary>
    private void LayoutWorkspace()
    {
        var ws = _shownWs;
        if (ws == null || ws != M.ActiveWorkspace) return;
        double w = _terminals.ActualWidth, h = _terminals.ActualHeight;
        if (w <= 0 || h <= 0) return;
        var area = new Rect(WorkspacePad, WorkspacePad, Math.Max(0, w - WorkspacePad * 2), Math.Max(0, h - WorkspacePad * 2));
        if (_bcBanner != null)
        {
            Put(_bcBanner, new Rect(area.X, area.Y, area.Width, BannerHeight));
            area = new Rect(area.X, area.Y + BannerHeight + 4, area.Width, Math.Max(0, area.Height - BannerHeight - 4));
        }
        var layout = ws.Arrange(area);
        _layout = layout;
        foreach (var p in ws.Panes())
        {
            if (!_paneChrome.TryGetValue(p.Id, out var c)) continue;
            var view = p.SessionId is { } id ? M.SessionById(id)?.View : null;
            if (!layout.Panes.TryGetValue(p, out var r))
            {
                // Tertutup panel yang dimaksimalkan: sembunyikan (WebView2 berhenti merender)
                c.Header.Visibility = c.Frame.Visibility = Visibility.Collapsed;
                if (c.Picker != null) c.Picker.Visibility = Visibility.Collapsed;
                if (view != null) view.Visibility = Visibility.Collapsed;
                continue;
            }
            var body = new Rect(r.X + 1, r.Y + PaneHeaderHeight, Math.Max(0, r.Width - 2), Math.Max(0, r.Height - PaneHeaderHeight - 1));
            Put(c.Header, new Rect(r.X, r.Y, r.Width, PaneHeaderHeight));
            Put(c.Frame, r);
            c.Header.Visibility = c.Frame.Visibility = Visibility.Visible;
            if (c.Picker != null) { Put(c.Picker, body); c.Picker.Visibility = Visibility.Visible; }
            if (view != null) { Put(view, body); view.Visibility = Visibility.Visible; }
        }
        foreach (var bar in _splitters.Values) bar.Visibility = Visibility.Collapsed;
        foreach (var (split, rect, _) in layout.Splitters)
            if (_splitters.TryGetValue(split, out var bar)) { Put(bar, rect); bar.Visibility = Visibility.Visible; }
    }

    /// <summary>Perbarui header & bingkai saja (fokus pindah, status sesi, maksimalkan). Struktur berubah → bangun ulang.</summary>
    private void RefreshWorkspaceChrome()
    {
        var ws = M.ActiveWorkspace;
        if (ws != _shownWs) { SyncTerminals(); return; }
        if (ws == null) return;
        var panes = ws.Panes();
        if (panes.Count != _paneChrome.Count || panes.Any(p => !_paneChrome.TryGetValue(p.Id, out var c) || c.SessionId != p.SessionId))
        {
            SyncTerminals();
            return;
        }
        foreach (var p in panes) FillHeader(ws, p, _paneChrome[p.Id]);
        LayoutWorkspace();
    }

    private static void Put(FrameworkElement e, Rect r)
    {
        e.HorizontalAlignment = HorizontalAlignment.Left;
        e.VerticalAlignment = VerticalAlignment.Top;
        e.Margin = new Thickness(r.X, r.Y, 0, 0);
        e.Width = Math.Max(0, r.Width);
        e.Height = Math.Max(0, r.Height);
    }

    private static void Fill(FrameworkElement e)
    {
        e.HorizontalAlignment = HorizontalAlignment.Stretch;
        e.VerticalAlignment = VerticalAlignment.Stretch;
        e.Margin = new Thickness(0);
        e.Width = e.Height = double.NaN;
    }

    /// <summary>Cukup ruang untuk membagi panel ini? (dipakai model sebelum membagi)</summary>
    private bool PaneHasRoom(TermWorkspace ws, WsPane p, SplitAxis axis)
    {
        Rect r;
        if (ws != _shownWs || _layout == null || !_layout.Panes.TryGetValue(p, out r))
            r = new Rect(0, 0, Math.Max(0, _terminals.ActualWidth - WorkspacePad * 2), Math.Max(0, _terminals.ActualHeight - WorkspacePad * 2));
        if (r.Width <= 0 || r.Height <= 0) return true;
        return TermWorkspace.CanSplit(r, axis);
    }

    // MARK: Header panel

    private void FillHeader(TermWorkspace ws, WsPane p, PaneChrome c)
    {
        var focused = ws.FocusedPaneId == p.Id;
        var maximized = ws.MaximizedPaneId == p.Id;
        var s = p.SessionId is { } id ? M.SessionById(id) : null;

        var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center };
        dot.Background = s?.State switch
        {
            TerminalSession.Status.Connected => Theme.Brush(Theme.Green),
            TerminalSession.Status.Connecting => Theme.Brush(s.Host.Color, 0.75),
            _ => Theme.Ink(0.28),
        };
        if (s?.State == TerminalSession.Status.Connecting) Ui.Pulse(dot);
        string status = s?.State switch
        {
            TerminalSession.Status.Connected => L.T("Tersambung"),
            TerminalSession.Status.Connecting => L.T("Menyambung…"),
            null => L.T("Panel kosong"),
            _ => L.T("Terputus"),
        };
        ToolTipService.SetToolTip(dot, status);

        var title = Ui.Text(s?.Title ?? L.T("Panel kosong"), 12, focused ? FontWeights.SemiBold : FontWeights.Medium, focused ? Theme.Text : Theme.Text2)
            .With(t => { t.TextTrimming = TextTrimming.CharacterEllipsis; t.VerticalAlignment = VerticalAlignment.Center; });
        var subText = s == null ? L.T("pilih host") : s.IsLocal ? L.T("lokal, {}", s.Local!.Name) : $"ssh, {s.Host.Username}";
        var sub = Ui.Text(subText, 11, fg: Theme.Text3).With(t => { t.TextTrimming = TextTrimming.CharacterEllipsis; t.VerticalAlignment = VerticalAlignment.Center; });
        var inBc = ws.InBroadcast(p);
        var orange = Theme.Brush(Theme.Orange);
        Button? bcBtn = null;
        if (s != null)
        {
            bcBtn = Ui.IconBtn("\uE95A", inBc ? L.T("Keluarkan panel ini dari broadcast") : L.T("Broadcast: ikutkan panel ini (ketik sekali, kirim ke banyak panel)"),
                () => M.TogglePaneBroadcast(ws, p), inBc ? orange : null, 10);
            if (inBc) bcBtn.Background = Theme.Brush(Theme.Orange, 0.22);
        }
        UIElement? bcTag = inBc ? Ui.Text("BROADCAST", 9.5, FontWeights.Bold, orange).With(t => t.VerticalAlignment = VerticalAlignment.Center) : null;

        var max = Ui.IconBtn(maximized ? "" : "", maximized ? L.T("Kembalikan ukuran panel (Ctrl+Shift+Enter)") : L.T("Maksimalkan panel (Ctrl+Shift+Enter)"), () => M.ToggleMaximize(ws, p), size: 10);
        var close = Ui.IconBtn(G.Close, L.T("Tutup panel (Ctrl+Shift+W)"), () => M.ClosePane(ws, p), size: 9);
        foreach (var b in new[] { bcBtn, max, close }) if (b != null) { b.Padding = new Thickness(6, 3, 6, 3); b.VerticalAlignment = VerticalAlignment.Center; }

        var row = Ui.Columns("Auto,Auto,*,Auto,Auto,Auto,Auto", 7, dot, title, sub, bcTag, bcBtn, max, close);
        row.Padding = new Thickness(10, 0, 4, 0);
        row.VerticalAlignment = VerticalAlignment.Stretch;

        var h = c.Header;
        h.Child = row;
        // Garis sorot di atas header panel yang fokus
        h.BorderThickness = new Thickness(0, 2, 0, 0);
        // Panel yang ikut broadcast selalu bergaris oranye (bukan hanya yang fokus)
        h.BorderBrush = inBc ? orange : focused ? Theme.AccentBrush : new SolidColorBrush(Colors.Transparent);
        h.Background = inBc ? Theme.Brush(Theme.Orange, focused ? 0.2 : 0.12) : focused ? Theme.Brush(Theme.Accent, 0.12) : Theme.Ink(0.045);
        h.Tapped -= OnHeaderTapped;
        h.Tapped += OnHeaderTapped;
        h.DoubleTapped -= OnHeaderDoubleTapped;
        h.DoubleTapped += OnHeaderDoubleTapped;
        h.Tag = p;
        h.ContextFlyout = PaneMenu(ws, p, s);

        var f = c.Frame;
        f.BorderThickness = new Thickness(inBc ? 2 : focused ? 1.5 : 1);
        f.BorderBrush = inBc ? Theme.Brush(Theme.Orange, focused ? 1 : 0.75) : focused ? Theme.Brush(Theme.Accent, 0.85) : Theme.Ink(0.12);
    }

    private void OnHeaderTapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: WsPane p } && M.ActiveWorkspace is { } ws) M.FocusWorkspacePane(ws, p);
    }

    private void OnHeaderDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: WsPane p } && M.ActiveWorkspace is { } ws) M.ToggleMaximize(ws, p);
    }

    private MenuFlyout PaneMenu(TermWorkspace ws, WsPane p, TerminalSession? s)
    {
        var f = new MenuFlyout();
        void Item(string t, Action a, string? glyph = null)
        {
            var i = new MenuFlyoutItem { Text = L.T(t) };
            if (glyph != null) i.Icon = new FontIcon { Glyph = glyph };
            i.Click += (_, _) => a();
            f.Items.Add(i);
        }
        Item("Bagi ke kanan", () => M.SplitPane(ws, p, SplitAxis.Columns), "");
        Item("Bagi ke bawah", () => M.SplitPane(ws, p, SplitAxis.Rows));
        if (s != null)
        {
            Item("Duplikat ke kanan (Ctrl+Shift+D)", () => M.SplitPane(ws, p, SplitAxis.Columns, duplicate: true));
            Item("Duplikat ke bawah (Ctrl+Shift+E)", () => M.SplitPane(ws, p, SplitAxis.Rows, duplicate: true));
        }
        f.Items.Add(new MenuFlyoutSeparator());
        Item(ws.MaximizedPaneId == p.Id ? "Kembalikan ukuran panel" : "Maksimalkan panel", () => M.ToggleMaximize(ws, p));
        if (s != null) Item(s.IsLocal ? "Buka ulang" : "Sambung ulang", s.Reconnect, G.Refresh);
        if (s != null) Item("Pindah ke tab tersendiri", () => M.DetachPane(ws, p));
        if (s != null) Item(ws.InBroadcast(p) ? "Keluarkan dari broadcast" : "Ikutkan dalam broadcast", () => M.TogglePaneBroadcast(ws, p));
        f.Items.Add(new MenuFlyoutSeparator());
        Item("Tutup panel", () => M.ClosePane(ws, p), G.Close);
        return f;
    }

    // MARK: Pemilih host (panel kosong)

    private (FrameworkElement, TextBox?) HostPicker(TermWorkspace ws, WsPane p)
    {
        var titleRow = Ui.Text(L.T("Buka di panel ini"), 13, FontWeights.SemiBold);
        var list = new ListView { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true };
        TextBox? box = null;
        var shown = M.Hosts;

        void Fill(string q)
        {
            shown = HostsPage.Filter(M.Hosts, q);
            list.Items.Clear();
            foreach (var h in shown) list.Items.Add(HostRow(h));
            if (shown.Length == 0 && M.Hosts.Length > 0)
                list.Items.Add(Ui.Secondary(L.T("Tidak ada host yang cocok dengan “{}”", q), 12).With(t => t.Margin = new Thickness(0, 4, 0, 4)));
            list.Items.Add(Ui.Text(L.T("Shell lokal"), 11, FontWeights.SemiBold, Theme.Text3).With(t => t.Margin = new Thickness(0, 6, 0, 0)));
            foreach (var sh in LocalShell.Available)
            {
                var name = sh.Id == "cmd" ? "Command Prompt (CMD)" : sh.Name;
                var row = Ui.Columns("Auto,*", 9, Ui.Icon(G.Terminal, 12, Theme.Text2), Ui.Text(name, 12.5));
                row.Tag = sh;
                ToolTipService.SetToolTip(row, sh.Path);
                list.Items.Add(row);
            }
        }

        list.ItemClick += (s, e) =>
        {
            switch (e.ClickedItem)
            {
                case FrameworkElement { Tag: string id } when M.HostById(id) is { } h: M.OpenInPane(ws, p, h); break;
                case FrameworkElement { Tag: LocalShell sh }: M.OpenInPane(ws, p, null, sh); break;
            }
        };

        UIElement top;
        if (M.Hosts.Length == 0)
        {
            top = Ui.Col(6, titleRow, Ui.Secondary(L.T("Belum ada host"), 12),
                Ui.Plain(Ui.Row(8, Ui.Icon(G.Add, 12, Theme.AccentBrush), Ui.Text(L.T("Tambah host"), 12.5, fg: Theme.AccentBrush)),
                    () => { M.Navigate(Section.Hosts); M.Edit(HostExt.Blank()); }));
        }
        else
        {
            var b = Ui.Field(L.T("Cari host…"));
            box = b;
            b.TextChanged += (s, e) => Fill(b.Text.Trim());
            // Enter: buka host pertama yang cocok
            b.KeyDown += (s, e) =>
            {
                if (e.Key != Windows.System.VirtualKey.Enter || shown.Length == 0) return;
                e.Handled = true;
                M.OpenInPane(ws, p, shown[0]);
            };
            b.GotFocus += (s, e) => { if (ws.FocusedPaneId != p.Id) M.FocusWorkspacePane(ws, p, false); };
            top = Ui.Col(8, titleRow, b);
        }
        Fill("");

        var content = Ui.Rows("Auto,*", 8, top, list);
        content.MaxWidth = 440;
        content.HorizontalAlignment = HorizontalAlignment.Stretch;
        var root = new Border
        {
            Child = content, Padding = new Thickness(14, 10, 14, 6),
            Background = Theme.Dark ? Theme.Brush("#0D1117") : Theme.Brush("#F6F8FA"),
        };
        root.Tapped += (s, e) => { if (ws.FocusedPaneId != p.Id) M.FocusWorkspacePane(ws, p, false); };
        return (root, box);
    }

    /// <summary>Baris host di daftar pilihan (menu "+" dan panel kosong): warna, nama, alamat. Tag = id host.</summary>
    private Grid HostRow(Host h)
    {
        var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Theme.Brush(h.Color), VerticalAlignment = VerticalAlignment.Center };
        var name = Ui.Text(h.Title(), 12.5, FontWeights.Medium).With(t => t.TextTrimming = TextTrimming.CharacterEllipsis);
        var addr = Ui.Text(h.DisplayAddress(M.HideAddresses), 11, fg: Theme.Text2).With(t => t.TextTrimming = TextTrimming.CharacterEllipsis);
        return Ui.Columns("Auto,*", 9, dot, Ui.Col(1, name, addr)).With(g => g.Tag = h.Id);
    }

    // MARK: Pemisah

    /// <summary>Pemisah antar panel yang bisa diseret (WinUI 3 tidak punya splitter bawaan).</summary>
    private sealed class SplitterBar : Grid
    {
        public readonly Border Line;

        public SplitterBar(SplitAxis axis)
        {
            ProtectedCursor = InputSystemCursor.Create(axis == SplitAxis.Columns ? InputSystemCursorShape.SizeWestEast : InputSystemCursorShape.SizeNorthSouth);
            Background = new SolidColorBrush(Colors.Transparent);
            Line = new Border
            {
                Background = Theme.Ink(0.08), CornerRadius = new CornerRadius(1),
                Width = axis == SplitAxis.Columns ? 2 : double.NaN, Height = axis == SplitAxis.Rows ? 2 : double.NaN,
                HorizontalAlignment = axis == SplitAxis.Columns ? HorizontalAlignment.Center : HorizontalAlignment.Stretch,
                VerticalAlignment = axis == SplitAxis.Rows ? VerticalAlignment.Center : VerticalAlignment.Stretch,
            };
            Children.Add(Line);
            PointerEntered += (s, e) => Line.Background = Theme.Brush(Theme.Accent, 0.7);
            PointerExited += (s, e) => { if (PointerCaptures == null || PointerCaptures.Count == 0) Line.Background = Theme.Ink(0.08); };
            ToolTipService.SetToolTip(this, L.T("Seret untuk mengubah ukuran · klik dua kali untuk menyamakan"));
        }
    }

    private void WireSplitter(SplitterBar bar, WsSplit split)
    {
        var dragging = false;
        bar.PointerPressed += (s, e) =>
        {
            if (!e.GetCurrentPoint(bar).Properties.IsLeftButtonPressed) return;
            dragging = bar.CapturePointer(e.Pointer);
            e.Handled = true;
        };
        bar.PointerMoved += (s, e) =>
        {
            if (!dragging || _layout == null) return;
            var entry = _layout.Splitters.FirstOrDefault(x => x.Split == split);
            if (entry.Split == null) return;
            var pt = e.GetCurrentPoint(_terminals).Position;
            split.Ratio = TermWorkspace.RatioAt(split, entry.Area, split.Axis == SplitAxis.Columns ? pt.X : pt.Y);
            LayoutWorkspace();
            e.Handled = true;
        };
        void End()
        {
            if (!dragging) return;
            dragging = false;
            bar.Line.Background = Theme.Ink(0.08);
        }
        bar.PointerReleased += (s, e) => { bar.ReleasePointerCapture(e.Pointer); End(); e.Handled = true; };
        bar.PointerCaptureLost += (s, e) => End();
        bar.DoubleTapped += (s, e) => { split.Ratio = 0.5; LayoutWorkspace(); e.Handled = true; };
    }

    // MARK: Tab & menu workspace

    private UIElement WorkspaceTab(TermWorkspace w, int index)
    {
        var active = M.ActiveWorkspaceId == w.Id;
        var icon = Ui.Icon("", 12, w.Broadcast ? Theme.Brush(Theme.Orange) : active ? Theme.AccentBrush : Theme.Text2);
        var title = Ui.Text(w.Name, 12, FontWeights.Medium, active ? Theme.Text : Theme.Text2).With(t => { t.MaxWidth = 160; t.TextTrimming = TextTrimming.CharacterEllipsis; });
        var count = Ui.Text(w.Panes().Count.ToString(), 10.5, FontWeights.SemiBold, Theme.Text3);
        var close = Ui.IconBtn(G.Close, L.T("Tutup workspace"), () => _ = CloseWorkspaceAsk(w), size: 8);
        close.Padding = new Thickness(4);
        close.Opacity = active ? 1 : 0.5;
        var tip = L.T("Workspace · {} panel · klik dua kali untuk ganti nama", w.Panes().Count) + (index < 9 ? $"  ·  Ctrl+Shift+{index + 1}" : "");
        var chip = TabChip(active, Ui.Row(7, icon, title, count, close), () => { if (M.ActiveWorkspaceId != w.Id) M.ActivateWorkspace(w); }, tip);
        _wsChips[chip] = w;
        chip.AddHandler(DoubleTappedEvent, new DoubleTappedEventHandler((s, e) => { e.Handled = true; RenameWorkspace(chip, w); }), true);
        var menu = new MenuFlyout();
        void Item(string t, Action a) { var i = new MenuFlyoutItem { Text = L.T(t) }; i.Click += (s, e) => a(); menu.Items.Add(i); }
        Item("Ganti nama", () => RenameWorkspace(chip, w));
        Item(w.SavedId != null ? "Simpan perubahan" : "Simpan workspace", () => M.SaveWorkspace(w));
        Item("Bubarkan (semua panel jadi tab)", () => M.DissolveWorkspace(w));
        menu.Items.Add(new MenuFlyoutSeparator());
        Item("Tutup", () => _ = CloseWorkspaceAsk(w));
        chip.ContextFlyout = menu;
        return chip;
    }

    private async System.Threading.Tasks.Task CloseWorkspaceAsk(TermWorkspace w)
    {
        var live = w.SessionIds.Count(id => M.SessionById(id) is { State: not TerminalSession.Status.Disconnected });
        if (live >= 2 && !await Ui.Confirm(L.T("Tutup workspace “{}”?", w.Name), L.T("{} sesi di workspace ini akan diputus.", live), L.T("Tutup")))
            return;
        M.CloseWorkspace(w);
    }

    private void RenameWorkspace(FrameworkElement anchor, TermWorkspace w)
    {
        var box = Ui.Field(L.T("Nama workspace"), w.Name, width: 240);
        var flyout = new Flyout { Content = Ui.Col(8, Ui.Text(L.T("Ganti nama workspace"), 12.5, FontWeights.SemiBold), box) };
        var cancelled = false;
        box.KeyDown += (s, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; flyout.Hide(); }
            else if (e.Key == Windows.System.VirtualKey.Escape) { e.Handled = true; cancelled = true; flyout.Hide(); }
        };
        flyout.Opened += (s, e) => { box.Focus(FocusState.Programmatic); box.SelectAll(); };
        // Enter atau klik di luar = simpan; Escape = batal
        flyout.Closed += (s, e) => { if (!cancelled) M.RenameWorkspace(w, box.Text); };
        flyout.ShowAt(anchor);
    }

    /// <summary>Menu "Tata letak" saat workspace tampil: preset, bagi panel fokus, bubarkan.</summary>
    private UIElement LayoutMenu(TermWorkspace w)
    {
        var f = new MenuFlyout();
        void Item(string t, Action a, string? glyph = null)
        {
            var i = new MenuFlyoutItem { Text = L.T(t) };
            if (glyph != null) i.Icon = new FontIcon { Glyph = glyph };
            i.Click += (s, e) => a();
            f.Items.Add(i);
        }
        Item("1 panel", () => M.ApplyPreset(w, WsPreset.One), "");
        Item("2 kolom", () => M.ApplyPreset(w, WsPreset.TwoColumns), "");
        Item("2 baris", () => M.ApplyPreset(w, WsPreset.TwoRows));
        Item("2 × 2", () => M.ApplyPreset(w, WsPreset.Grid2x2), "");
        Item("3 kolom", () => M.ApplyPreset(w, WsPreset.ThreeColumns));
        f.Items.Add(new MenuFlyoutSeparator());
        Item("Bagi panel ke kanan", () => M.SplitPane(w, w.Focused, SplitAxis.Columns));
        Item("Bagi panel ke bawah", () => M.SplitPane(w, w.Focused, SplitAxis.Rows));
        if (w.Focused.SessionId != null) Item("Duplikat panel ke kanan (Ctrl+Shift+D)", () => M.SplitPane(w, w.Focused, SplitAxis.Columns, duplicate: true));
        f.Items.Add(new MenuFlyoutSeparator());
        Item(w.SavedId != null ? "Simpan perubahan workspace" : "Simpan workspace", () => M.SaveWorkspace(w), G.Save);
        Item("Bubarkan workspace (semua panel jadi tab)", () => M.DissolveWorkspace(w));
        var b = new DropDownButton
        {
            Content = Ui.Row(6, Ui.Icon("", 12), Ui.Text(L.T("Tata letak") + $" · {w.Panes().Count}", 12)),
            Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0), Flyout = f,
        };
        ToolTipService.SetToolTip(b, L.T("Preset panel dan pembagian panel yang fokus"));
        return b;
    }

    /// <summary>Tombol Broadcast di toolbar: semua panel / panel terpilih / matikan.</summary>
    private UIElement BroadcastMenu(TermWorkspace w)
    {
        var on = w.Broadcast;
        var f = new MenuFlyout();
        var all = new ToggleMenuFlyoutItem { Text = L.T("Semua panel di workspace  (Ctrl+Shift+B)"), IsChecked = on && w.BroadcastAll };
        all.Click += (s, e) => M.SetBroadcast(w, true, true);
        var picked = new ToggleMenuFlyoutItem { Text = L.T("Panel terpilih (pilih lewat tombol di header panel)"), IsChecked = on && !w.BroadcastAll };
        picked.Click += (s, e) => M.SetBroadcast(w, true, false);
        var off = new MenuFlyoutItem { Text = L.T("Matikan broadcast"), IsEnabled = on };
        off.Click += (s, e) => M.SetBroadcast(w, false, w.BroadcastAll);
        f.Items.Add(all); f.Items.Add(picked); f.Items.Add(new MenuFlyoutSeparator()); f.Items.Add(off);
        var fg = on ? Theme.Brush(Theme.Orange) : Theme.Text2;
        var label = on ? (w.BroadcastAll ? L.T("Broadcast · semua") : L.T("Broadcast · {} panel", w.BroadcastSessions.Count)) : "Broadcast";
        var b = new DropDownButton
        {
            Content = Ui.Row(6, Ui.Icon("\uE95A", 12, fg), Ui.Text(label, 12, on ? FontWeights.SemiBold : FontWeights.Normal, fg)),
            Background = on ? Theme.Brush(Theme.Orange, 0.16) : new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0), Flyout = f,
        };
        ToolTipService.SetToolTip(b, L.T("Ketik sekali, kirim ke banyak panel"));
        return b;
    }

    /// <summary>Baris workspace tersimpan di menu "+": buka (klik) atau hapus.</summary>
    private UIElement SavedWorkspaceRow(SavedWorkspace sw, Action hide)
    {
        var label = Ui.Row(8, Ui.Icon("\uF0E2", 12, Theme.Text2),
            Ui.Text(sw.Name, 12.5).With(t => { t.TextTrimming = TextTrimming.CharacterEllipsis; t.MaxWidth = 180; }),
            Ui.Text(L.T("{} panel", sw.PaneCount), 11, fg: Theme.Text3));
        var open = Ui.Plain(label, () => { hide(); _ = OpenSavedAsk(sw); });
        open.HorizontalAlignment = HorizontalAlignment.Stretch;
        open.HorizontalContentAlignment = HorizontalAlignment.Left;
        ToolTipService.SetToolTip(open, L.T("Buka workspace tersimpan ({} sesi)", sw.SessionCount));
        var del = Ui.IconBtn(G.Delete, L.T("Hapus workspace tersimpan"), () => { hide(); _ = DeleteSavedAsk(sw); }, size: 10);
        del.Padding = new Thickness(6, 4, 6, 4);
        return Ui.Columns("*,Auto", 4, open, del);
    }

    /// <summary>Buka workspace tersimpan; lebih dari 6 sesi → tanya dulu (sambungkan semua / tata letak saja).</summary>
    private async System.Threading.Tasks.Task OpenSavedAsk(SavedWorkspace sw)
    {
        var connect = true;
        var n = sw.SessionCount;
        if (n > 6 && !M.Workspaces.Any(w => w.SavedId == sw.Id))
        {
            var d = Ui.Dialog(L.T("Buka workspace “{}”?", sw.Name),
                new TextBlock { Text = L.T("Workspace ini berisi {} sesi. Sambungkan semuanya sekarang, atau buka tata letaknya saja lalu pilih host per panel?", n), TextWrapping = TextWrapping.WrapWholeWords },
                L.T("Sambungkan {} sesi", n));
            d.SecondaryButtonText = L.T("Tata letak saja");
            var r = await d.ShowAsync();
            if (r == ContentDialogResult.None) return;
            connect = r == ContentDialogResult.Primary;
        }
        M.OpenSavedWorkspace(sw, connect);
    }

    private async System.Threading.Tasks.Task DeleteSavedAsk(SavedWorkspace sw)
    {
        if (await Ui.Confirm(L.T("Hapus workspace tersimpan “{}”?", sw.Name), L.T("Hanya tata letaknya yang dihapus — host dan sesi yang sedang terbuka tidak terpengaruh.")))
            M.DeleteSavedWorkspace(sw.Id);
    }
}

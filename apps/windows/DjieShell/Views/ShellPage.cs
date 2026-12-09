using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace DjieShell.Views;

/// <summary>Dasar halaman: render ulang saat kategori perubahan tertentu terjadi.</summary>
internal abstract class PageBase : Grid
{
    protected readonly AppModel M = App.Model;
    private readonly HashSet<string> _watch;
    private bool _subscribed;

    protected PageBase(params string[] watch)
    {
        _watch = [.. watch];
        Subscribe();
        Loaded += (_, _) => Subscribe();
        Unloaded += (_, _) => { if (_subscribed) { M.Changed -= OnChange; _subscribed = false; } };
    }

    private void Subscribe()
    {
        if (_subscribed) return;
        M.Changed += OnChange;
        _subscribed = true;
    }

    private void OnChange(string what) { if (_watch.Contains(what)) OnModelChanged(what); }

    protected virtual void OnModelChanged(string what) => Render();

    protected abstract void Render();
}

/// <summary>Jendela utama setelah vault terbuka: sidebar, strip tab, konten, inspector host.</summary>
internal sealed partial class ShellPage : Grid
{
    private readonly AppModel M = App.Model;
    private readonly Border _sidebar = new();
    private readonly Border _tabStrip = new() { Height = 44 };
    private readonly Grid _content = new();
    private readonly Grid _terminals = new();
    private readonly Border _inspector = new() { Width = 392 };
    private readonly Border _serverPanel = new() { Visibility = Visibility.Collapsed };
    private ServerStats? _shownStats;
    private readonly Border _toast = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(0, 0, 0, 26), Padding = new Thickness(16, 9, 16, 10), CornerRadius = new CornerRadius(20),
        Visibility = Visibility.Collapsed, IsHitTestVisible = false
    };
    private readonly Action<string> _onChange;
    private Section? _shownSection;
    private bool _shownHome = true;

    public ShellPage()
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(236) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        SetColumn(_sidebar, 0);
        var body = new Grid { Children = { _content, _terminals, _serverPanel } };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        SetColumnSpan(_content, 2);
        SetColumn(_serverPanel, 1);
        var main = Ui.Rows("Auto,*", 0, _tabStrip, body);
        SetColumn(main, 1);
        SetColumn(_inspector, 2);
        Children.Add(_sidebar);
        Children.Add(main);
        Children.Add(_inspector);
        var toastLayer = new Grid { IsHitTestVisible = false, Children = { _toast } };
        SetColumnSpan(toastLayer, 3);
        Children.Add(toastLayer);
        // Lapisan seret & lepas (bayangan tab + penanda zona), di atas terminal
        SetColumnSpan(_dragLayer, 3);
        Children.Add(_dragLayer);

        _onChange = OnChange;
        M.Changed += _onChange;
        M.PaneHasRoom = PaneHasRoom;
        _terminals.SizeChanged += (s, e) => LayoutWorkspace();
        Retheme();
        SyncTerminals();
    }

    public void Detach() { M.Changed -= _onChange; M.PaneHasRoom = null; }

    /// <summary>Gambar ulang semua bagian (mis. setelah ganti tema terang/gelap). View terminal tidak dibuat ulang.</summary>
    public void Retheme()
    {
        Background = Theme.Bg;
        _sidebar.Background = Theme.Panel;
        _sidebar.BorderBrush = Theme.Ink(0.06);
        _sidebar.BorderThickness = new Thickness(0, 0, 1, 0);
        _inspector.Background = Theme.Panel;
        _inspector.BorderBrush = Theme.Ink(0.07);
        _inspector.BorderThickness = new Thickness(1, 0, 0, 0);
        _toast.Background = Theme.Dark ? Theme.Brush("#1B222C", 0.97) : Theme.Brush("#FFFFFF", 0.98);
        _toast.BorderBrush = Theme.Ink(0.1);
        _toast.BorderThickness = new Thickness(1);
        _shownSection = null;
        RenderSidebar();
        RenderTabs();
        RenderContent();
        RenderInspector();
        foreach (var s in M.Sessions) if (s.ThemeId == null) s.PushTheme();
    }

    private void OnChange(string what)
    {
        switch (what)
        {
            case "theme": Retheme(); break;
            case "nav": RenderSidebar(); RenderTabs(); RenderContent(); break;
            case "data": case "sync": case "update": RenderSidebar(); RenderTabs(); break;
            case "sessions": SyncTerminals(); RenderTabs(); RenderContent(); M.SyncServerStats(); RenderServerPanel(); break;
            case "serverinfo": RenderTabs(); RenderServerPanel(); break;
            case "session": RenderTabs(); RefreshWorkspaceChrome(); break;
            // Fokus panel / maksimalkan: header & tata letak saja, terminal tidak dibangun ulang
            case "pane": RenderTabs(); RefreshWorkspaceChrome(); M.SyncServerStats(); RenderServerPanel(); break;
            case "editing": RenderInspector(); break;
            case "toast": RenderToast(); break;
            case "db": RenderTabs(); if (M.Section == Section.Database) { _shownSection = null; RenderContent(); } break;
        }
    }

    // MARK: Sidebar

    private void RenderSidebar()
    {
        var logo = new Image { Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appx:///Assets/logo.png")), Width = 34, Height = 34 };
        var version = new Border
        {
            Background = Theme.Brush(Theme.Accent, 0.14), CornerRadius = new CornerRadius(8), Padding = new Thickness(5, 0, 5, 1),
            Child = new TextBlock { Text = Config.Version, FontSize = 9.5, FontFamily = Theme.MonoFont, FontWeight = FontWeights.SemiBold, Foreground = Theme.AccentBrush }
        };
        var name = Ui.Col(1, Ui.Text("Djie Shell", 15, FontWeights.Bold), Ui.Row(5, Ui.Text("SSH Client", 10.5, fg: Theme.Text2), version));
        var gear = Ui.IconBtn(G.Settings, L.T("Pengaturan (Ctrl+,)"), () => M.Navigate(Section.Settings));
        var header = Ui.Columns("Auto,*,Auto", 10, logo, name, gear);
        header.Margin = new Thickness(16, 2, 10, 16);

        var list = Ui.Col(3);
        var first = true;
        foreach (var (id, title, items) in SectionInfo.Groups.Append(("community", "Komunitas", SectionInfo.Community)))
        {
            // Grup bisa dilipat (diingat); grup berisi menu aktif tetap terbuka
            var folded = Collapsed.Contains(id) && !items.Contains(M.Section);
            var chevron = Ui.Icon(folded ? G.ChevronRight : G.ChevronDown, 8, Theme.Text3);
            chevron.Opacity = folded ? 1 : 0;
            var head = Ui.Columns("*,Auto", 6, Ui.Caps(L.T(title)), chevron);
            var btn = Ui.Plain(head, () => ToggleGroup(id), new Thickness(10, 3, 10, 3));
            btn.HorizontalAlignment = HorizontalAlignment.Stretch;
            btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            btn.Margin = new Thickness(0, first ? 0 : 10, 0, 1);
            btn.PointerEntered += (_, _) => chevron.Opacity = 1;
            btn.PointerExited += (_, _) => chevron.Opacity = folded ? 1 : 0;
            ToolTipService.SetToolTip(btn, folded ? L.T("Buka grup") : L.T("Lipat grup"));
            list.Children.Add(btn);
            if (!folded) foreach (var s in items) list.Children.Add(SidebarRow(s));
            first = false;
        }
        var scroll = new ScrollViewer { Content = list, Padding = new Thickness(10, 0, 10, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };

        var bottom = Ui.Col(0);
        if (M.Update is { } u && !M.UpdateDismissed) bottom.Children.Add(UpdateCard(u));
        bottom.Children.Add(AccountFooter());

        _sidebar.Child = Ui.Rows("Auto,*,Auto", 0, header, scroll, bottom);
    }

    private static HashSet<string> Collapsed => [.. (Settings.Str("sidebar.collapsed") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)];

    private void ToggleGroup(string id)
    {
        var set = Collapsed;
        if (!set.Remove(id)) set.Add(id);
        Settings.Set("sidebar.collapsed", string.Join(",", set.OrderBy(x => x)));
        RenderSidebar();
    }

    private int Badge(Section s) => s switch
    {
        Section.Dashboard => M.Dashboard.Attention, Section.Hosts => M.Hosts.Length, Section.Team => M.Teams.Length, Section.Keychain => M.Keys.Length, Section.Snippets => M.Snippets.Length,
        Section.Forwarding => M.Forwards.Length, Section.Database => M.Databases.Length, Section.LocalServer => M.Stack.Services.Count(x => x.Running), _ => 0,
    };

    private UIElement SidebarRow(Section s)
    {
        var selected = M.HomeShown && M.Section == s;
        // Gaya Tenang: ikon garis satu warna (aksen saat dipilih); Aurora: kotak warna-warni
        UIElement icon = Theme.Calm
            ? new FontIcon { Glyph = s.Glyph(), FontSize = 14, Width = 20, Foreground = selected ? Theme.AccentBrush : Theme.Text2 }
            : Ui.TintIcon(s.Glyph(), s.Tint());
        var title = Ui.Text(s.Title(), 13, selected ? FontWeights.SemiBold : FontWeights.Medium, selected ? Theme.Text : Theme.Text2);
        var n = Badge(s);
        UIElement? badge = n > 0 ? Ui.Pill(n.ToString()) : null;
        var row = Ui.Columns("Auto,*,Auto", 11, icon, title, badge);
        var bar = new Border { Width = 3, Height = 16, CornerRadius = new CornerRadius(2), Background = Theme.Brush(s.Tint()), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-8, 0, 0, 0), Visibility = selected && !Theme.Calm ? Visibility.Visible : Visibility.Collapsed };
        var b = Ui.Plain(new Grid { Children = { row, bar } }, () => { M.Navigate(s); }, new Thickness(8, 6, 8, 6));
        b.Height = Theme.Calm ? 34 : 38;
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        b.Background = selected ? Theme.Ink(Theme.Calm ? 0.075 : 0.09) : new SolidColorBrush(Colors.Transparent);
        b.CornerRadius = new CornerRadius(Theme.Calm ? 7 : 10);
        return b;
    }

    /// <summary>Simpan pilihan bahasa; berlaku setelah app dibuka ulang (teks dibaca sekali saat mulai).</summary>
    internal static async System.Threading.Tasks.Task SetLanguage(string choice)
    {
        if (L10n.Choice == choice) return;
        L10n.Choice = choice;
        var d = Ui.Dialog(L.T("Bahasa / Language"), Ui.Secondary(L.T("Bahasa diterapkan setelah Djie Shell dibuka ulang."), 13, true), L.T("Buka ulang sekarang"), L.T("Nanti"));
        if (await d.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            if (Environment.ProcessPath is { } exe) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false });
            Application.Current.Exit();
        }
        catch (Exception e) { App.Model.Flash(Errors.Text(e)); }
    }

    private UIElement UpdateCard(AvailableUpdate u)
    {
        var close = Ui.IconBtn(G.Close, L.T("Tutup"), () => { M.UpdateDismissed = true; RenderSidebar(); }, size: 9);
        var top = Ui.Columns("Auto,*,Auto", 6, Ui.Icon(G.Sparkle, 13, Theme.BrandGradient), Ui.Text(L.T("Versi {} tersedia", u.Version), 12, FontWeights.SemiBold), close);
        UIElement buttons = M.UpdateProgress is { } p
            ? Ui.Col(6, Ui.Secondary(L.T("Mengunduh update… {}%", (int)Math.Round(p * 100)), 11), new ProgressBar { Minimum = 0, Maximum = 1, Value = p, IsIndeterminate = p <= 0 })
            : Ui.Row(6, Ui.Primary(L.T("Update sekarang"), null, () => _ = M.InstallUpdate()), Ui.Secondary(L.T("Catatan"), null, () => Ui.Open(u.Page)));
        return new Border
        {
            Margin = new Thickness(10, 8, 10, 0), Padding = new Thickness(12), CornerRadius = new CornerRadius(10),
            Background = Theme.Brush(Theme.Accent, 0.08), BorderBrush = Theme.Brush(Theme.Accent, 0.35), BorderThickness = new Thickness(1),
            Child = Ui.Col(8, top, Ui.Secondary(L.T("Kamu memakai {}.", Config.Version), 11), buttons)
        };
    }

    private UIElement AccountFooter()
    {
        var avatar = Ui.Avatar(M.ProfileName, M.AccountEmail, 30);
        var failed = M.Sync is SyncKind.Failed or SyncKind.NeedsLogin;
        var status = Ui.Text(M.SyncStatusText, 11, fg: failed ? Theme.Brush(Theme.Orange) : Theme.Text2);
        var text = Ui.Col(1, Ui.Text(M.ProfileName ?? M.AccountEmail ?? L.T("Tanpa akun"), 12, FontWeights.Medium), status);
        var menu = Ui.IconBtn(G.More, L.T("Akun"), () => { });
        var f = new MenuFlyout();
        void Item(string t, Action a) { var i = new MenuFlyoutItem { Text = L.T(t) }; i.Click += (_, _) => a(); f.Items.Add(i); }
        if (M.AccountEmail == null) Item("Hubungkan Google Drive…", () => _ = ConnectGoogle());
        else if (M.Sync == SyncKind.NeedsLogin) Item("Masuk ulang Google…", () => _ = ConnectGoogle());
        else { Item("Sinkronkan sekarang", M.SyncNow); f.Items.Add(new MenuFlyoutSeparator()); Item("Putuskan akun Google", M.DisconnectGoogle); }
        f.Items.Add(new MenuFlyoutSeparator());
        Item("Lihat profil", () => M.Navigate(Section.Account));
        Item("Kunci vault", M.Lock);
        menu.Flyout = f;
        var row = Ui.Columns("Auto,*,Auto", 10, avatar, text, menu);
        var card = Ui.Plain(row, () => M.Navigate(Section.Account), new Thickness(12));
        card.Background = Theme.Ink(0.03);
        card.CornerRadius = new CornerRadius(10);
        card.Margin = new Thickness(10);
        card.HorizontalAlignment = HorizontalAlignment.Stretch;
        if (M.SyncError is { } err) ToolTipService.SetToolTip(card, err);
        return card;
    }

    private async System.Threading.Tasks.Task ConnectGoogle()
    {
        try { await M.SignInGoogle(); }
        catch (AuthCancelledException) { }
        catch (Exception e) { M.Flash(Errors.Text(e)); }
    }

    // MARK: Strip tab

    private void RenderTabs()
    {
        var dbActive = M.DbTabs.Any(M.DbTabActive);
        _wsChips.Clear();
        var home = TabChip(M.HomeShown && !dbActive, Ui.Icon(G.Apps, 13), HomeClicked, null);
        ToolTipService.SetToolTip(home, L.T("Daftar host (Ctrl+Shift+0)"));
        var tabs = Ui.Row(6);
        // Tab sesi biasa lalu workspace (sesi di dalam workspace tidak tampil sebagai tab sendiri)
        var entries = M.TabEntries();
        for (int i = 0; i < entries.Count; i++)
            tabs.Children.Add(entries[i] is TermWorkspace w ? WorkspaceTab(w, i) : SessionTab((TerminalSession)entries[i], i));
        foreach (var ws in M.DbTabs) tabs.Children.Add(DbTab(ws));
        var tabScroll = new ScrollViewer
        {
            Content = tabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Enabled, VerticalScrollMode = ScrollMode.Disabled
        };
        var right = Ui.Row(6);
        if (M.ActiveSession is { IsLocal: false })
        {
            var on = M.ShowServerInfo;
            var info = Ui.Plain(Ui.Row(6, Ui.Icon("\uE9D9", 12, on ? Theme.AccentBrush : Theme.Text2), Ui.Text(L.T("Info server"), 12, on ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal, on ? Theme.AccentBrush : Theme.Text2)),
                () => M.ToggleServerInfo(), new Thickness(10, 5, 10, 5));
            if (on) info.Background = Theme.Brush(Theme.Accent, 0.14);
            ToolTipService.SetToolTip(info, L.T("Spesifikasi & grafik server (Ctrl+Shift+I)"));
            right.Children.Add(info);
        }
        if (!M.HomeShown && !dbActive)
        {
            if (M.ActiveWorkspace is { } aw) right.Children.Add(LayoutMenu(aw));
            else right.Children.Add(SplitMenu());
            if (M.ActiveWorkspace is { } bw && bw.SessionIds.Count() >= 2) right.Children.Add(BroadcastMenu(bw));
            right.Children.Add(AutocompleteMenu());
            if (M.Snippets.Length > 0)
            {
                var sn = new DropDownButton { Content = Ui.Row(6, Ui.Icon(G.Code, 12), Ui.Text("Snippet", 12)), Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0) };
                var f = new MenuFlyout();
                foreach (var s in M.Snippets)
                {
                    var item = new MenuFlyoutItem { Text = s.Label };
                    item.Click += (_, _) => M.RunInActiveSession(s);
                    f.Items.Add(item);
                }
                sn.Flyout = f;
                ToolTipService.SetToolTip(sn, L.T("Jalankan snippet di tab ini"));
                right.Children.Add(sn);
            }
        }
        // Tab baru: klik "+" atau panahnya = menu host tersimpan (bisa dicari) + shell lokal
        var add = new SplitButton { Content = Ui.Icon(G.Add, 12), Padding = new Thickness(8, 4, 8, 4), Height = 30 };
        var addMenu = NewTabFlyout();
        add.Flyout = addMenu;
        add.Click += (_, _) => addMenu.ShowAt(add);
        ToolTipService.SetToolTip(add, L.T("Tab baru — pilih host atau shell lokal (terminal lokal: Ctrl+Shift+T)"));
        var tabsAndAdd = Ui.Columns("Auto,Auto", 6, tabScroll, add);
        tabsAndAdd.HorizontalAlignment = HorizontalAlignment.Left;
        var strip = Ui.Columns("Auto,*,Auto", 6, home, tabsAndAdd, right);
        strip.Padding = new Thickness(10, 0, 10, 0);
        _tabStrip.Child = strip;
        _tabStrip.Background = Theme.Dark ? Theme.Brush("#0D1117") : Theme.Brush("#EEF1F5");
        _tabStrip.BorderBrush = Theme.Ink(0.07);
        _tabStrip.BorderThickness = new Thickness(0, 0, 0, 1);
    }

    private static Button TabChip(bool active, UIElement content, Action select, string? tip)
    {
        var b = Ui.Plain(content, select, new Thickness(10, 0, 10, 0));
        b.Height = 30;
        b.Background = active ? Theme.Ink(0.1) : new SolidColorBrush(Colors.Transparent);
        b.BorderBrush = active ? Theme.Ink(0.08) : new SolidColorBrush(Colors.Transparent);
        b.BorderThickness = new Thickness(1);
        if (tip != null) ToolTipService.SetToolTip(b, tip);
        return b;
    }

    private UIElement SessionTab(TerminalSession s, int index)
    {
        var active = M.ActiveSessionId == s.Id;
        var dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4) };
        dot.Background = s.State switch
        {
            TerminalSession.Status.Connected => Theme.Brush(Theme.Green),
            TerminalSession.Status.Connecting => Theme.Brush(s.Host.Color, 0.7),
            _ => Theme.Ink(0.3),
        };
        if (s.State == TerminalSession.Status.Connecting && !s.IsLocal) Ui.Pulse(dot);
        UIElement mark = s.IsLocal ? Ui.Icon(G.Terminal, 11, active ? Theme.Text : Theme.Text2) : dot;
        var title = Ui.Text(s.Title, 12, FontWeights.Medium, active ? Theme.Text : Theme.Text2).With(t => t.MaxWidth = 150);
        var close = Ui.IconBtn(G.Close, L.T("Tutup tab (Ctrl+Shift+W)"), () => M.Close(s), size: 8);
        close.Padding = new Thickness(4);
        close.Opacity = active ? 1 : 0.5;
        var tip = s.Host.DisplayAddress(M.HideAddresses) + (index < 9 ? $"  ·  Ctrl+Shift+{index + 1}" : "");
        if (s.IsLocal) tip = s.Local!.Name + (index < 9 ? $"  ·  Ctrl+Shift+{index + 1}" : "");
        var chip = TabChip(active, Ui.Row(7, mark, title, close), () => M.Activate(s), tip);
        var menu = new MenuFlyout();
        void Item(string t, Action a) { var i = new MenuFlyoutItem { Text = L.T(t) }; i.Click += (_, _) => a(); menu.Items.Add(i); }
        Item(s.IsLocal ? "Buka ulang" : "Sambung ulang", s.Reconnect);
        Item("Duplikat tab", () => { if (s.Local is { } l) M.OpenLocalTerminal(l); else M.Connect([s.Host.Id]); });
        if (!s.IsLocal) Item("Buka SFTP", () => _ = M.OpenSftp(s.Host));
        menu.Items.Add(new MenuFlyoutSeparator());
        Item("Tutup", () => M.Close(s));
        chip.ContextFlyout = menu;
        // Seret tab ke panel workspace (atau ke terminal tab lain) untuk menempelkannya
        WireDrag(chip, () => new DragState { SessionId = s.Id, Title = s.Title });
        return chip;
    }

    /// <summary>Tombol beranda: dari tab database kembali ke halaman yang terakhir (bukan tetap di tab database).</summary>
    private void HomeClicked()
    {
        if (M.DbTabs.Any(M.DbTabActive)) M.Navigate(Section.Hosts);
        else M.ShowHome();
    }

    /// <summary>Tab koneksi database (tab SQL): ikon database, nama koneksi, tombol tutup.</summary>
    private UIElement DbTab(DbWorkspace ws)
    {
        var active = M.DbTabActive(ws);
        var tint = DbPreset.Find(ws.Conn).Color;
        var icon = Ui.Icon(G.Database, 11, Theme.Brush(tint));
        if (ws.State == DbWorkspace.Status.Connecting) Ui.Pulse(icon);
        var name = ws.Caption ?? ws.Conn.Title();
        var title = Ui.Text(name, 12, FontWeights.Medium, active ? Theme.Text : Theme.Text2).With(t => t.MaxWidth = 150);
        var close = Ui.IconBtn(G.Close, L.T("Tutup koneksi"), () => M.CloseDatabase(ws), size: 8);
        close.Padding = new Thickness(4);
        close.Opacity = active ? 1 : 0.5;
        var tip = ws.Conn.Engine.Title() + (ws.SqlTarget ?? ws.ActiveDatabase) switch { { Length: > 0 } db => "  ·  " + db, _ => "" };
        var chip = TabChip(active, Ui.Row(7, icon, title, close), () => M.ActivateDb(ws), tip);
        var menu = new MenuFlyout();
        void Item(string t, Action a) { var i = new MenuFlyoutItem { Text = L.T(t) }; i.Click += (_, _) => a(); menu.Items.Add(i); }
        Item("Sambung ulang", () => { M.ActivateDb(ws); _ = ws.Connect(M.SshTarget(ws.Conn.SshHostId)); });
        Item("Duplikat tab", () => _ = M.OpenDatabase(ws.Conn, duplicate: true));
        menu.Items.Add(new MenuFlyoutSeparator());
        Item("Tutup", () => M.CloseDatabase(ws));
        chip.ContextFlyout = menu;
        return chip;
    }

    /// <summary>Menu tombol "+": host tersimpan (kotak cari + daftar yang bisa di-scroll), lalu shell lokal.</summary>
    private Flyout NewTabFlyout()
    {
        var flyout = new Flyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
        TextBlock Header(string t) => Ui.Text(t, 11, FontWeights.SemiBold, Theme.Text3).With(x => x.Margin = new Thickness(4, 2, 0, 0));
        Button Entry(UIElement content, Action a) => Ui.Plain(content, () => { flyout.Hide(); a(); });

        TextBox? search = null;
        // Dibangun saat dibuka supaya host yang baru ditambah langsung muncul
        void Build()
        {
            var body = Ui.Col(6, Header(L.T("Hosts")));
            body.Width = 300;
            if (M.Hosts.Length == 0)
            {
                body.Children.Add(Ui.Secondary(L.T("Belum ada host"), 12.5).With(t => t.Margin = new Thickness(4, 0, 0, 0)));
                body.Children.Add(Entry(Ui.Row(8, Ui.Icon(G.Add, 12, Theme.AccentBrush), Ui.Text(L.T("Tambah host"), 12.5, fg: Theme.AccentBrush)),
                    () => { M.Navigate(Section.Hosts); M.Edit(HostExt.Blank()); }));
            }
            else
            {
                var box = Ui.Field(L.T("Cari host…"));
                search = box;
                var list = new ListView { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true, MaxHeight = 300 };
                var empty = Ui.Secondary("", 12).With(t => t.Margin = new Thickness(4, 0, 0, 0));
                var shown = M.Hosts;
                void Fill(string q)
                {
                    shown = HostsPage.Filter(M.Hosts, q);
                    list.Items.Clear();
                    foreach (var h in shown) list.Items.Add(HostRow(h));
                    empty.Text = shown.Length == 0 ? L.T("Tidak ada host yang cocok dengan “{}”", q) : "";
                    empty.Visibility = shown.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                }
                void Open(string id) { flyout.Hide(); M.Connect([id]); }
                box.TextChanged += (_, _) => Fill(box.Text.Trim());
                // Enter di kotak cari: buka host pertama yang cocok
                box.KeyDown += (_, e) =>
                {
                    if (e.Key != Windows.System.VirtualKey.Enter || shown.Length == 0) return;
                    e.Handled = true;
                    Open(shown[0].Id);
                };
                list.ItemClick += (_, e) => { if (e.ClickedItem is FrameworkElement { Tag: string id }) Open(id); };
                Fill("");
                body.Children.Add(box);
                body.Children.Add(list);
                body.Children.Add(empty);
            }

            // Koneksi database tersimpan: buka sebagai tab SQL
            if (M.Databases.Length > 0)
            {
                body.Children.Add(new Border { Height = 1, Background = Theme.Ink(0.08), Margin = new Thickness(0, 2, 0, 2) });
                body.Children.Add(Header(L.T("Database")));
                var dbList = Ui.Col(2);
                foreach (var c in M.Databases)
                {
                    var label = Ui.Row(8, Ui.Icon(G.Database, 12, Theme.Brush(DbPreset.Find(c).Color)),
                        Ui.Text(c.Title(), 12.5).With(t => { t.TextTrimming = TextTrimming.CharacterEllipsis; t.MaxWidth = 250; }));
                    dbList.Children.Add(Entry(label, () => _ = M.OpenDatabase(c)));
                }
                body.Children.Add(new ScrollViewer { Content = dbList, MaxHeight = 180, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            }

            body.Children.Add(new Border { Height = 1, Background = Theme.Ink(0.08), Margin = new Thickness(0, 2, 0, 2) });
            body.Children.Add(Header(L.T("Workspace")));
            var newWs = Ui.Row(8, Ui.Icon("\uF0E2", 12, Theme.AccentBrush), Ui.Text(L.T("Workspace baru"), 12.5),
                Ui.Text(L.T("beberapa terminal dalam satu tab"), 11, fg: Theme.Text3));
            body.Children.Add(Entry(newWs, () => M.NewWorkspace()));
            // Workspace tersimpan: tata letak + host tiap panel
            var saved = M.SavedWorkspaces;
            if (saved.Count > 0)
            {
                var savedList = Ui.Col(2);
                foreach (var sw in saved.OrderByDescending(x => x.SavedAt)) savedList.Children.Add(SavedWorkspaceRow(sw, flyout.Hide));
                body.Children.Add(new ScrollViewer { Content = savedList, MaxHeight = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            }

            body.Children.Add(new Border { Height = 1, Background = Theme.Ink(0.08), Margin = new Thickness(0, 2, 0, 2) });
            body.Children.Add(Header(L.T("Shell lokal")));
            foreach (var sh in LocalShell.Available)
            {
                var name = sh.Id == "cmd" ? "Command Prompt (CMD)" : sh.Name;
                var label = Ui.Row(8, Ui.Icon(G.Terminal, 12, Theme.Text2), Ui.Text(name, 12.5),
                    sh.Id == LocalShell.Default.Id ? Ui.Text(L.T("  (bawaan)").Trim(), 11, fg: Theme.Text3) : null);
                ToolTipService.SetToolTip(label, sh.Path);
                body.Children.Add(Entry(label, () => { Settings.Set(Settings.LocalShell, sh.Id); M.OpenLocalTerminal(sh); }));
            }

            flyout.Content = body;
        }
        flyout.Opening += (_, _) => { search = null; Build(); };
        flyout.Opened += (_, _) =>
        {
            search?.Focus(FocusState.Programmatic);
        };
        return flyout;
    }

    /// <summary>Menu Split untuk tab biasa: tab ini dijadikan workspace bersama panel baru (duplikat, tab lain, atau host lain).</summary>
    private UIElement SplitMenu()
    {
        var f = new MenuFlyout();
        void Item(string t, Action a)
        {
            var i = new MenuFlyoutItem { Text = L.T(t) };
            i.Click += (s, e) => a();
            f.Items.Add(i);
        }
        Item("Duplikat ke kanan  (Ctrl+Shift+D)", () => M.SplitActive(SplitAxis.Columns));
        Item("Duplikat ke bawah  (Ctrl+Shift+E)", () => M.SplitActive(SplitAxis.Rows));
        var others = M.Sessions.Where(x => x.Id != M.ActiveSessionId && M.WorkspaceOf(x.Id) == null).ToList();
        if (others.Count > 0)
        {
            var sub = new MenuFlyoutSubItem { Text = L.T("Gabung tab") };
            foreach (var o in others) { var it = new MenuFlyoutItem { Text = o.Title }; it.Click += (s, e) => M.SplitWith(o); sub.Items.Add(it); }
            f.Items.Add(sub);
        }
        if (M.Hosts.Length > 0)
        {
            var sub = new MenuFlyoutSubItem { Text = L.T("Host baru") };
            foreach (var h in M.Hosts) { var it = new MenuFlyoutItem { Text = h.Title() }; it.Click += (s, e) => M.SplitNew(h); sub.Items.Add(it); }
            f.Items.Add(sub);
        }
        f.Items.Add(new MenuFlyoutSeparator());
        Item("Workspace baru (kosong)", () => M.NewWorkspace());
        var b = new DropDownButton
        {
            Content = Ui.Row(6, Ui.Icon("\uE89F", 12), Ui.Text("Split", 12)),
            Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0), Flyout = f,
        };
        ToolTipService.SetToolTip(b, L.T("Bagi layar: jadikan tab ini workspace dengan beberapa panel"));
        return b;
    }

    private UIElement AutocompleteMenu()
    {
        var on = Settings.Bool(Settings.Autocomplete, true);
        var b = new DropDownButton
        {
            Content = Ui.Row(6, Ui.Icon(on ? "" : "", 12, on ? Theme.AccentBrush : Theme.Text2), Ui.Text("Autocomplete", 12, fg: on ? Theme.AccentBrush : Theme.Text2)),
            Background = new SolidColorBrush(Colors.Transparent), BorderThickness = new Thickness(0)
        };
        var f = new MenuFlyout();
        var toggle = new ToggleMenuFlyoutItem { Text = L.T("Saran perintah saat mengetik"), IsChecked = on };
        toggle.Click += (_, _) => { Settings.Set(Settings.Autocomplete, toggle.IsChecked); M.PushAutocompleteConfig(); RenderTabs(); };
        var clear = new MenuFlyoutItem { Text = L.T("Hapus riwayat perintah ({})", CommandHistory.Count), Icon = new FontIcon { Glyph = G.Delete } };
        clear.Click += async (_, _) =>
        {
            if (await Ui.Confirm(L.T("Hapus semua riwayat perintah?"), L.T("Riwayat hanya tersimpan di PC ini dan dipakai untuk saran autocomplete.")))
            { CommandHistory.Clear(); M.PushAutocompleteConfig(); }
        };
        f.Items.Add(toggle); f.Items.Add(new MenuFlyoutSeparator()); f.Items.Add(clear);
        b.Flyout = f;
        ToolTipService.SetToolTip(b, L.T("Saran perintah dari riwayat, snippet, dan perintah umum"));
        return b;
    }

    // MARK: Konten

    private void RenderServerPanel()
    {
        var st = M.ActiveSessionId != null ? M.ServerStats : null;
        if (st == _shownStats) return;
        _shownStats = st;
        _serverPanel.Child = st == null ? null : new ServerInfoPanel(st);
        _serverPanel.Visibility = st == null ? Visibility.Collapsed : Visibility.Visible;
        if (st != null) Ui.StaggerIn(_serverPanel, 0);
    }

    private void RenderContent()
    {
        var home = M.HomeShown;
        _terminals.Visibility = home ? Visibility.Collapsed : Visibility.Visible;
        if (!home) SyncTerminals();
        _content.Visibility = home ? Visibility.Visible : Visibility.Collapsed;
        if (!home) { _shownHome = false; return; }
        if (_shownSection == M.Section && _shownHome && _content.Children.Count > 0) return;
        _shownSection = M.Section;
        _shownHome = true;
        FrameworkElement page = M.Section switch
        {
            Section.Dashboard => new DashboardPage(),
            Section.ServerAdmin => new AdminPage(),
            Section.Hosts => new HostsPage(),
            Section.Team => new TeamPage(),
            Section.Keychain => new KeychainPage(),
            Section.Forwarding => new ForwardingPage(),
            Section.Sftp => new SftpPage(),
            Section.Database => new DatabasePage(),
            Section.LocalServer => new StackPage(),
            Section.Docker => new DockerPage(),
            Section.Snippets => new SnippetsPage(),
            Section.KnownHosts => new KnownHostsPage(),
            Section.Logs => new LogsPage(),
            Section.Donate => new DonatePage(),
            Section.About => new AboutPage(),
            Section.Settings => new SettingsPage(),
            _ => new AccountPage(),
        };
        _content.Children.Clear();
        _content.Children.Add(page);
        var v = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(page);
        var a = v.Compositor.CreateScalarKeyFrameAnimation();
        a.InsertKeyFrame(0, 0); a.InsertKeyFrame(1, 1);
        a.Duration = TimeSpan.FromMilliseconds(220);
        v.StartAnimation("Opacity", a);
    }

    private void RenderInspector()
    {
        if (M.EditingHost is { } h)
        {
            var wasHidden = _inspector.Visibility == Visibility.Collapsed || _inspector.Child == null;
            _inspector.Child = new HostEditor(h);
            _inspector.Visibility = Visibility.Visible;
            if (wasHidden)
            {
                var v = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(_inspector);
                Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetIsTranslationEnabled(_inspector, true);
                var a = v.Compositor.CreateVector3KeyFrameAnimation();
                a.InsertKeyFrame(0, new System.Numerics.Vector3(60, 0, 0)); a.InsertKeyFrame(1, System.Numerics.Vector3.Zero);
                a.Duration = TimeSpan.FromMilliseconds(260);
                v.StartAnimation("Translation", a);
            }
        }
        else
        {
            _inspector.Child = null;
            _inspector.Visibility = Visibility.Collapsed;
        }
    }

    private void RenderToast()
    {
        if (M.Toast is { } t)
        {
            _toast.Child = Ui.Row(8, Ui.Icon(G.Info, 13, Theme.AccentBrush), Ui.Text(t, 13, FontWeights.Medium).With(x => x.MaxWidth = 560));
            _toast.Visibility = Visibility.Visible;
            Ui.StaggerIn(_toast, 0);
        }
        else _toast.Visibility = Visibility.Collapsed;
    }
}

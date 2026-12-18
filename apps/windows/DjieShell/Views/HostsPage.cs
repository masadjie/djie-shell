using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;
using uniffi.djie_core;

namespace DjieShell.Views;

/// <summary>Daftar host: grid / list, grup, cari, multi-pilih (Ctrl+klik), klik dua kali untuk connect.</summary>
internal sealed class HostsPage : PageBase
{
    private string _query = "";
    private readonly StackPanel _groups = new() { Spacing = 26 };
    private readonly Border _selectionBar = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 24) };
    private TextBlock? _subtitle;
    // Grup yang ditutup ("" = bagian HOSTS). Disimpan lokal per perangkat, bukan di vault.
    private readonly HashSet<string> _collapsed = [.. Settings.List(Settings.CollapsedGroups)];
    // Saat mencari semua grup berisi hasil terbuka; klik judul saat mencari hanya berlaku sampai kata cari berubah.
    private readonly HashSet<string> _searchCollapsed = [];
    private string[] _shownGroups = [];

    private bool IsGrid => (Settings.Str(Settings.HostLayout) ?? "grid") == "grid";

    public HostsPage() : base("data", "selection", "sessions", "logs", "editing")
    {
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var body = Ui.Col(26);
        body.Padding = new Thickness(28, 24, 28, 100);
        body.Children.Add(Header());
        body.Children.Add(_groups);
        scroll.Content = body;
        Children.Add(scroll);
        Children.Add(_selectionBar);
        Render();
    }

    private UIElement Header()
    {
        _subtitle = Ui.Secondary("");
        var left = Ui.Col(2, Ui.Title("Hosts").With(t => t.TextTrimming = TextTrimming.None), _subtitle);
        left.MinWidth = 96;
        ToolTipService.SetToolTip(left, L.T("Ctrl+klik untuk memilih beberapa host · klik dua kali untuk connect"));
        var layout = Ui.Segmented(["Grid", "List"], IsGrid ? 0 : 1, i => { Settings.Set(Settings.HostLayout, i == 0 ? "grid" : "list"); Render(); RerenderHeader(); });
        layout.Width = 130;
        layout.Name = "layoutSwitch";
        var eye = Ui.IconBtn(M.HideAddresses ? G.EyeOff : G.Eye, M.HideAddresses ? L.T("Tampilkan alamat host") : L.T("Sembunyikan alamat host"), () => { M.HideAddresses = !M.HideAddresses; RerenderHeader(); });
        eye.Background = Theme.Ink(0.07);
        var search = Ui.Search(L.T("Cari host, IP, tag…"), _query, q => { _query = q; _searchCollapsed.Clear(); Render(); }, M.EditingHost == null ? 220 : 160);
        var add = Ui.Primary(L.T("Host Baru"), G.Add, () => M.Edit(HostExt.Blank()));
        ToolTipService.SetToolTip(add, L.T("Host baru (Ctrl+N)"));
        var import = Ui.IconBtn(G.Download, L.T("Impor dari PuTTY, WinSCP, MobaXterm, ssh config…"), () => _ = ImportHostsDialog.Show());
        import.Background = Theme.Ink(0.07);
        var right = Ui.Row(8, layout, eye, search, import, add);
        return Ui.Columns("*,Auto", 12, left, right).With(g => g.Name = "header");
    }

    private void RerenderHeader()
    {
        if (Children[0] is ScrollViewer { Content: StackPanel body })
        {
            body.Children[0] = Header();
            Render();
        }
    }

    private Host[] Filtered() => Filter(M.Hosts, _query);

    /// <summary>Host yang cocok dengan kata cari (label, alamat, user, grup, tag). Dipakai juga menu tab baru.</summary>
    public static Host[] Filter(Host[] hosts, string query)
    {
        var q = query.Trim().ToLowerInvariant();
        if (q.Length == 0) return hosts;
        return hosts.Where(h => new[] { h.Label, h.Hostname, h.Username, h.Group ?? "" }.Concat(h.Tags).Any(s => s.ToLowerInvariant().Contains(q))).ToArray();
    }

    protected override void OnModelChanged(string what)
    {
        if (what == "editing") RerenderHeader(); else Render();
    }

    protected override void Render()
    {
        if (_subtitle != null)
        {
            var online = M.OnlineCount;
            _subtitle.Text = (L10n.English && M.Hosts.Length == 1 ? "1 server" : L.T("{} server", M.Hosts.Length)) + (online > 0 ? L.T("  ·  ● {} terhubung", online) : "");
        }
        _groups.Children.Clear();
        var hosts = Filtered();
        if (M.Hosts.Length == 0)
        {
            _groups.Children.Add(Ui.EmptyState(G.Server, L.T("Belum ada host"), L.T("Tambahkan server pertamamu, lalu connect dengan satu klik."),
                Ui.Row(10, Ui.Primary(L.T("Tambah host"), G.Add, () => M.Edit(HostExt.Blank())),
                    Ui.Secondary(L.T("Impor dari aplikasi lain"), G.Download, () => _ = ImportHostsDialog.Show()))));
        }
        else if (hosts.Length == 0)
        {
            _groups.Children.Add(Ui.Secondary(L.T("Tidak ada host yang cocok dengan “{}”", _query)).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 60, 0, 0); }));
        }
        else
        {
            var groups = hosts.GroupBy(h => string.IsNullOrWhiteSpace(h.Group) ? "" : h.Group!.Trim())
                .OrderBy(g => g.Key == "" ? 1 : 0).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);
            int n = 0;
            _shownGroups = groups.Select(g => g.Key).ToArray();
            foreach (var g in groups)
            {
                var collapsed = IsCollapsed(g.Key);
                FrameworkElement items;
                if (IsGrid)
                {
                    var rep = new ItemsRepeater
                    {
                        Layout = new UniformGridLayout { MinItemWidth = 260, MinItemHeight = 182, MinColumnSpacing = 14, MinRowSpacing = 14, ItemsStretch = UniformGridLayoutItemsStretch.Fill },
                        ItemsSource = g.Select(h => (object)Tile(h, true, n++)).ToList()
                    };
                    items = rep;
                }
                else
                {
                    var col = Ui.Col(6);
                    foreach (var h in g) col.Children.Add(Tile(h, false, n++));
                    items = col;
                }
                items.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
                var section = Ui.Col(12);
                section.Children.Add(GroupHeader(g.Key, g.Count(), items));
                section.Children.Add(items);
                _groups.Children.Add(section);
            }
        }
        RenderSelectionBar(hosts);
    }

    private static bool CtrlDown() =>
        InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);

    private string AuthLabel(Host h) => h.Auth switch { AuthMethod.Password => "Password", AuthMethod.Key => "SSH Key", _ => "Agent" };
    private string AuthGlyph(Host h) => h.Auth switch { AuthMethod.Password => G.Lock, AuthMethod.Key => G.Key, _ => G.Person };

    private FrameworkElement Tile(Host h, bool grid, int index)
    {
        var selected = M.Selection.Contains(h.Id);
        var live = M.Sessions.Any(s => s.Host.Id == h.Id && s.State == TerminalSession.Status.Connected);
        double size = grid ? 46 : 34;

        var iconBox = new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.28),
            Background = selected ? Theme.BrandGradient : Theme.TintGradient(h.Color),
            BorderBrush = Theme.Brush("#FFFFFF", Theme.Calm ? 0 : 0.25), BorderThickness = new Thickness(Theme.Calm ? 0 : 1),
            Child = new FontIcon { Glyph = selected ? G.Check : h.IsTeam() ? G.People : G.Server, FontSize = size * 0.38, Foreground = selected ? Theme.Brush("#000000", 0.72) : Theme.TintFg(h.Color, true) }
        };
        var icon = new Grid { Width = size, Height = size, Children = { iconBox } };
        if (live)
            icon.Children.Add(new Border
            {
                Width = size * 0.28, Height = size * 0.28, CornerRadius = new CornerRadius(size), Background = Theme.Brush(Theme.Green),
                BorderBrush = Theme.Bg, BorderThickness = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -4, -4, 0)
            });
        iconBox.Tapped += (_, e) => { M.ToggleSelect(h.Id); e.Handled = true; };

        var title = Ui.Text(h.Title(), grid ? 15 : 13, FontWeights.SemiBold);
        var addr = Ui.Text(h.DisplayAddress(M.HideAddresses), grid ? 12 : 11, fg: Theme.Text2, mono: true);
        var connect = Ui.Primary(grid ? L.T("Connect") : "", G.Bolt, () => M.Connect([h.Id]));
        connect.Padding = new Thickness(10, 4, 10, 5);
        ToolTipService.SetToolTip(connect, L.T("Connect"));
        var edit = Ui.IconBtn(G.Edit, L.T("Edit"), () => M.Edit(h));
        if (h.IsTeam()) { edit.Visibility = Visibility.Collapsed; ToolTipService.SetToolTip(edit, null); }

        var tags = Ui.Row(5);
        foreach (var t in h.Tags.Take(grid ? 3 : 4))
            tags.Children.Add(new Border
            {
                Background = Theme.Brush(h.Color, 0.13), CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 2, 7, 3),
                Child = new TextBlock { Text = t, FontSize = 10, FontWeight = FontWeights.Medium, Foreground = Theme.Brush(h.Color) }
            });
        if (h.Tags.Length == 0 && grid) tags.Children.Add(Ui.Row(5, Ui.Icon(AuthGlyph(h), 10, Theme.Text3), Ui.Text(AuthLabel(h), 10, fg: Theme.Text3)));

        UIElement content;
        if (grid)
        {
            var actions = Ui.Row(2, edit, h.IsTeam() ? null : Ui.IconBtn(G.Copy, L.T("Duplikat"), () => Duplicate(h)));
            actions.Opacity = 0;
            var chip = StatusChip(h, live);
            var top = Ui.Columns("Auto,*,Auto", 8, icon, new Border(), new Grid { Children = { chip, actions } });
            var bottom = Ui.Columns("*,Auto", 8, tags, connect);
            content = Ui.Col(12, top, Ui.Col(3, title, addr), bottom);
            content = new Border { Padding = new Thickness(16), Child = content };
            var card = MakeCard(content, 16, selected, h);
            card.PointerEntered += (_, _) => { if (M.Selection.Count == 0) { actions.Opacity = 1; chip.Opacity = 0; } };
            card.PointerExited += (_, _) => { actions.Opacity = 0; chip.Opacity = 1; };
            Ui.StaggerIn(card, index);
            return card;
        }
        else
        {
            var authL = Ui.Row(5, Ui.Icon(AuthGlyph(h), 11, Theme.Text3), Ui.Text(AuthLabel(h), 11, fg: Theme.Text3));
            authL.Width = 90;
            var chip = StatusChip(h, live);
            var row = Ui.Columns("Auto,Auto,*,Auto,Auto,Auto", 14, icon, Ui.Col(1, title, addr).With(c => c.MinWidth = 180), tags, authL, chip, Ui.Row(4, edit, connect));
            var card = MakeCard(new Border { Padding = new Thickness(12, 9, 12, 9), Child = row }, 12, selected, h);
            Ui.StaggerIn(card, index);
            return card;
        }
    }

    private Border MakeCard(UIElement content, double radius, bool selected, Host h)
    {
        var card = new Border
        {
            Child = content, CornerRadius = new CornerRadius(radius), Background = Theme.Card,
            BorderBrush = selected ? Theme.AccentBrush : Theme.CardStroke, BorderThickness = new Thickness(selected ? 2 : 1)
        };
        card.PointerEntered += (_, _) => { card.Background = Theme.CardHover; if (!selected) card.BorderBrush = Theme.Brush(h.Color, 0.45); };
        card.PointerExited += (_, _) => { card.Background = Theme.Card; if (!selected) card.BorderBrush = Theme.CardStroke; };
        Ui.HoverLift(card);
        card.Tapped += (_, _) => { if (CtrlDown() || M.Selection.Count > 0) M.ToggleSelect(h.Id); };
        card.DoubleTapped += (_, _) => { if (M.Selection.Count == 0) M.Connect([h.Id]); };
        card.ContextFlyout = Menu(h);
        return card;
    }

    private UIElement StatusChip(Host h, bool live)
    {
        if (live)
        {
            var dot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = Theme.Brush(Theme.Green) };
            Ui.Pulse(dot);
            return new Border
            {
                Background = Theme.Brush(Theme.Green, 0.12), CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 3, 8, 4), VerticalAlignment = VerticalAlignment.Top,
                Child = Ui.Row(5, dot, Ui.Text(L.T("Terhubung"), 10, FontWeights.SemiBold, Theme.Brush(Theme.Green)))
            };
        }
        var last = M.Logs.FirstOrDefault(l => l.HostId == h.Id);
        if (last != null)
        {
            var b = new Border
            {
                Background = Theme.Ink(0.05), CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 3, 8, 4), VerticalAlignment = VerticalAlignment.Top,
                Child = Ui.Text(Ui.Relative(Ui.FromMs(last.StartedAt)), 10, FontWeights.Medium, Theme.Text3)
            };
            ToolTipService.SetToolTip(b, L.T("Terakhir connect"));
            return b;
        }
        return Ui.Text(L.T("Belum pernah"), 10, FontWeights.Medium, Theme.Text3).With(t => t.VerticalAlignment = VerticalAlignment.Top);
    }

    private MenuFlyout Menu(Host h)
    {
        var f = new MenuFlyout();
        void Item(string t, string glyph, Action a)
        {
            var i = new MenuFlyoutItem { Text = L.T(t), Icon = new FontIcon { Glyph = glyph } };
            i.Click += (_, _) => a();
            f.Items.Add(i);
        }
        Item("Connect", G.Bolt, () => M.Connect([h.Id]));
        Item("Buka SFTP", G.Folder, () => _ = M.OpenSftp(h));
        if (h.IsTeam())
            f.Items.Add(new MenuFlyoutItem { Text = L.T("Host tim · hanya admin yang bisa mengubah"), IsEnabled = false, Icon = new FontIcon { Glyph = G.People } });
        else
        {
            Item("Edit", G.Edit, () => M.Edit(h));
            Item("Duplikat", G.Copy, () => Duplicate(h));
        }
        f.Items.Add(new MenuFlyoutSeparator());
        Item("Salin alamat", G.Link, () => { Ui.CopyText(h.Address()); M.Flash(L.T("Alamat disalin")); });
        if (h.IsTeam()) return f;
        f.Items.Add(MoveMenu(h));
        f.Items.Add(new MenuFlyoutSeparator());
        var del = new MenuFlyoutItem { Text = L.T("Hapus"), Icon = new FontIcon { Glyph = G.Delete }, Foreground = Theme.Brush("#E5484D") };
        del.Click += async (_, _) => { if (await Ui.Confirm(L.T("Hapus host “{}”?", h.Title()), L.T("Host akan dihapus dari vault di semua perangkat yang tersinkron."))) M.Delete(h); };
        f.Items.Add(del);
        return f;
    }

    // MARK: Grup

    private bool Searching => _query.Trim().Length > 0;
    private HashSet<string> CollapseSet => Searching ? _searchCollapsed : _collapsed;
    private bool IsCollapsed(string key) => CollapseSet.Contains(key);

    private void SaveCollapsed() => Settings.Set(Settings.CollapsedGroups, _collapsed.Count == 0 ? null : _collapsed.OrderBy(x => x).ToArray());

    private void SetCollapsed(string key, bool on)
    {
        if (on) CollapseSet.Add(key); else CollapseSet.Remove(key);
        if (!Searching) SaveCollapsed();
    }

    /// <summary>Expand all / Collapse all: semua grup yang sedang tampil.</summary>
    private void SetAllCollapsed(bool on)
    {
        foreach (var k in _shownGroups) { if (on) CollapseSet.Add(k); else CollapseSet.Remove(k); }
        if (!Searching) SaveCollapsed();
        Render();
    }

    /// <summary>Grup diganti nama / digabung: status buka-tutup ikut nama baru. Digabung = status grup tujuan dipakai.</summary>
    private void RenameCollapsed(string old, string name, bool merged)
    {
        if (_collapsed.Remove(old) && !merged) _collapsed.Add(name);
        SaveCollapsed();
        Render();
    }

    /// <summary>Judul grup: klik untuk menutup / membuka daftar host (chevron di kiri). Tombol "…" (muncul saat hover)
    /// dan menu klik kanan berisi Expand all / Collapse all, plus ganti nama / hapus untuk grup milik sendiri.
    /// Bagian "Hosts" (tanpa grup) dan grup host tim tidak bisa diubah.</summary>
    private Grid GroupHeader(string name, int count, FrameworkElement items)
    {
        var collapsed = IsCollapsed(name);
        var rotate = new RotateTransform { Angle = collapsed ? -90 : 0, CenterX = 5, CenterY = 5 };
        var chevron = new FontIcon { Glyph = G.ChevronDown, FontSize = 10, Width = 10, Height = 10, Foreground = Theme.Text3, RenderTransform = rotate };
        var title = Ui.Row(8, chevron, Ui.Caps(name == "" ? "Hosts" : L.Msg(name)), Ui.Pill(count.ToString()));
        var line = new Border { Height = 1, Background = Theme.Ink(0.07), VerticalAlignment = VerticalAlignment.Center };
        var own = name != "" && M.Groups.Contains(name);

        var menu = GroupMenu(name, own);
        var more = Ui.IconBtn(G.More, L.T("Opsi grup"), () => { }, size: 12);
        more.Flyout = menu;
        more.Padding = new Thickness(6, 2, 6, 2);
        more.Opacity = 0;
        more.GotFocus += (_, _) => more.Opacity = 1;
        more.LostFocus += (_, _) => more.Opacity = 0;
        // Klik tombol menu tidak ikut menutup / membuka grup
        more.Tapped += (_, e) => e.Handled = true;
        var head = Ui.Columns("Auto,Auto,*", 6, title, more, line);
        head.Background = new SolidColorBrush(Colors.Transparent);
        head.ContextFlyout = menu;
        ToolTipService.SetToolTip(title, collapsed ? L.T("Klik untuk membuka") : L.T("Klik untuk menutup"));
        head.PointerEntered += (_, _) => more.Opacity = 1;
        head.PointerExited += (_, _) => { if (more.FocusState == FocusState.Unfocused) more.Opacity = 0; };
        head.Tapped += (_, e) =>
        {
            if (e.Handled) return;
            var close = items.Visibility == Visibility.Visible;
            SetCollapsed(name, close);
            items.Visibility = close ? Visibility.Collapsed : Visibility.Visible;
            ToolTipService.SetToolTip(title, close ? L.T("Klik untuk membuka") : L.T("Klik untuk menutup"));
            Animate(rotate, "Angle", close ? -90 : 0);
            if (!close) { items.Opacity = 0; Animate(items, "Opacity", 1); }
        };
        return head;
    }

    private static void Animate(DependencyObject target, string property, double to)
    {
        var a = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimation
        {
            To = to, Duration = new Duration(TimeSpan.FromMilliseconds(180)), EnableDependentAnimation = true,
            EasingFunction = new Microsoft.UI.Xaml.Media.Animation.CubicEase { EasingMode = Microsoft.UI.Xaml.Media.Animation.EasingMode.EaseOut }
        };
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(a, target);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(a, property);
        var sb = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
        sb.Children.Add(a);
        sb.Begin();
    }

    private MenuFlyout GroupMenu(string name, bool own)
    {
        var f = new MenuFlyout();
        var expand = new MenuFlyoutItem { Text = L.T("Buka semua grup"), Icon = new FontIcon { Glyph = G.ChevronDown } };
        expand.Click += (_, _) => SetAllCollapsed(false);
        var collapse = new MenuFlyoutItem { Text = L.T("Tutup semua grup"), Icon = new FontIcon { Glyph = G.ChevronRight } };
        collapse.Click += (_, _) => SetAllCollapsed(true);
        f.Items.Add(expand);
        f.Items.Add(collapse);
        if (!own) return f;
        var rename = new MenuFlyoutItem { Text = L.T("Ganti nama grup"), Icon = new FontIcon { Glyph = G.Rename } };
        rename.Click += (_, _) => _ = RenameGroup(name);
        var del = new MenuFlyoutItem { Text = L.T("Hapus grup"), Icon = new FontIcon { Glyph = G.Delete }, Foreground = Theme.Brush("#E5484D") };
        del.Click += (_, _) => _ = DeleteGroup(name);
        f.Items.Add(new MenuFlyoutSeparator());
        f.Items.Add(rename);
        f.Items.Add(new MenuFlyoutSeparator());
        f.Items.Add(del);
        return f;
    }

    private int OwnCount(string group) => M.OwnHosts.Count(h => h.Group?.Trim() == group);

    /// <summary>Minta nama grup. Tombol simpan mati selama nama kosong. Kembalikan nama tanpa spasi di awal/akhir.</summary>
    private static async System.Threading.Tasks.Task<string?> AskGroupName(string title, string text, string primary)
    {
        var field = Ui.Field(L.T("Nama grup"), text);
        var d = Ui.Dialog(title, field, primary);
        d.IsPrimaryButtonEnabled = text.Trim().Length > 0;
        field.TextChanged += (_, _) => d.IsPrimaryButtonEnabled = field.Text.Trim().Length > 0;
        field.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter && field.Text.Trim().Length > 0) { d.Hide(); field.Tag = "ok"; } };
        field.Loaded += (_, _) => { field.Focus(FocusState.Programmatic); field.SelectAll(); };
        var ok = await d.ShowAsync() == ContentDialogResult.Primary || field.Tag as string == "ok";
        var name = field.Text.Trim();
        return ok && name.Length > 0 ? name : null;
    }

    private async System.Threading.Tasks.Task RenameGroup(string old)
    {
        if (await AskGroupName(L.T("Ganti nama grup"), old, L.T("Ganti nama")) is not { } name || name == old) return;
        if (M.GroupNamed(name, old) is { } other)
        {
            var n = OwnCount(old);
            var merge = await Ui.Confirm(L.T("Gabungkan ke grup “{}”?", other),
                L.T("Grup “{}” sudah ada. {} host dari “{}” akan dipindah ke sana.", other, n, old), L.T("Gabungkan"), destructive: false);
            if (!merge) return;
            if (M.RenameGroup(old, other)) { RenameCollapsed(old, other, merged: true); M.Flash(L.T("Grup “{}” digabung ke “{}”", old, other)); }
            return;
        }
        if (M.RenameGroup(old, name)) { RenameCollapsed(old, name, merged: false); M.Flash(L.T("Grup diganti nama menjadi “{}”", name)); }
    }

    private async System.Threading.Tasks.Task DeleteGroup(string name)
    {
        var n = OwnCount(name);
        var msg = L10n.English && n == 1
            ? "1 host will move to HOSTS (no group). Hosts are not deleted."
            : L.T("{} host akan dipindah ke HOSTS (tanpa grup). Host tidak ikut terhapus.", n);
        if (!await Ui.Confirm(L.T("Hapus grup “{}”?", name), msg, L.T("Hapus grup"))) return;
        M.DeleteGroup(name);
        if (_collapsed.Remove(name)) SaveCollapsed();
        M.Flash(L.T("Grup “{}” dihapus", name));
    }

    /// <summary>Submenu "Pindah ke grup". Kalau host ini termasuk host yang dipilih, semua host terpilih ikut pindah.</summary>
    private MenuFlyoutSubItem MoveMenu(Host h)
    {
        var sub = new MenuFlyoutSubItem { Text = L.T("Pindah ke grup"), Icon = new FontIcon { Glyph = G.Folder } };
        IEnumerable<string> Targets() => M.Selection.Contains(h.Id) ? M.Selection.ToArray() : [h.Id];
        var current = h.Group?.Trim() ?? "";
        foreach (var g in M.Groups)
        {
            var i = new MenuFlyoutItem { Text = L.Msg(g), Icon = new FontIcon { Glyph = g == current ? G.Check : G.Folder } };
            i.Click += (_, _) => M.MoveToGroup(Targets(), g);
            sub.Items.Add(i);
        }
        if (M.Groups.Length > 0) sub.Items.Add(new MenuFlyoutSeparator());
        var create = new MenuFlyoutItem { Text = L.T("Grup baru…"), Icon = new FontIcon { Glyph = G.NewFolder } };
        create.Click += async (_, _) =>
        {
            var ids = Targets().ToArray();
            if (await AskGroupName(L.T("Grup baru"), "", L.T("Pindahkan")) is { } name) M.MoveToGroup(ids, name);
        };
        sub.Items.Add(create);
        var none = new MenuFlyoutItem { Text = L.T("Tanpa grup"), Icon = new FontIcon { Glyph = current == "" ? G.Check : G.Close }, IsEnabled = current != "" || Targets().Count() > 1 };
        none.Click += (_, _) => M.MoveToGroup(Targets(), null);
        sub.Items.Add(none);
        return sub;
    }

    private void Duplicate(Host h)
    {
        var copy = h with { Id = "", Label = L.T("{} (salinan)", h.Title()) };
        if (M.Save(copy) is { } saved) M.Flash(L.T("“{}” dibuat", saved.Title()));
    }

    private void RenderSelectionBar(Host[] visible)
    {
        if (M.Selection.Count == 0) { _selectionBar.Visibility = Visibility.Collapsed; return; }
        var count = new Border
        {
            Background = Theme.BrandGradient, CornerRadius = new CornerRadius(11), Padding = new Thickness(8, 1, 8, 2),
            Child = Ui.Text(M.Selection.Count.ToString(), 12, FontWeights.Bold, Theme.Brush("#000000", 0.8))
        };
        var row = Ui.Row(10, count, Ui.Text(L.T("host dipilih"), 13),
            Ui.Secondary(L.T("Pilih semua"), null, () => M.SetSelection(visible.Select(h => h.Id))),
            Ui.Secondary(L.T("Batal"), null, () => M.SetSelection([])),
            Ui.Primary(L.T("Connect semua"), G.Bolt, () => M.Connect(M.Hosts.Where(h => M.Selection.Contains(h.Id)).Select(h => h.Id).ToList())));
        _selectionBar.Child = row;
        _selectionBar.Padding = new Thickness(14, 10, 10, 10);
        _selectionBar.CornerRadius = new CornerRadius(14);
        _selectionBar.Background = Theme.Dark ? Theme.Brush("#161B23", 0.97) : Theme.Brush("#FFFFFF", 0.98);
        _selectionBar.BorderBrush = Theme.Ink(0.1);
        _selectionBar.BorderThickness = new Thickness(1);
        _selectionBar.Shadow = new ThemeShadow();
        _selectionBar.Translation = new System.Numerics.Vector3(0, 0, 24);
        if (_selectionBar.Visibility == Visibility.Collapsed) { _selectionBar.Visibility = Visibility.Visible; Ui.StaggerIn(_selectionBar, 0); }
    }
}

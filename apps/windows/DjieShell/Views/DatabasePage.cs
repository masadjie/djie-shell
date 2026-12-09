using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using uniffi.djie_core;
using Popup = Microsoft.UI.Xaml.Controls.Primitives.Popup;

namespace DjieShell.Views;

/// <summary>Database: daftar koneksi, atau workspace ala phpMyAdmin untuk koneksi yang terbuka.</summary>
internal sealed class DatabasePage : PageBase
{
    private DbWorkspace? _ws;
    private readonly Action _wsChanged;
    private string _treeFilter = "";
    private string _overviewFilter = "";
    private TextBox? _sqlBox;
    private readonly Action _targetChanged;
    private DispatcherQueueTimer? _adviceTimer;
    // Bagian target database tab SQL yang sedang tampil: diperbarui langsung tanpa membangun ulang editor
    private DropDownButton? _dbBtn;
    private TextBlock? _dbName;
    private TextBlock? _hint;
    private ProgressRing? _catalogRing;
    private TextBlock? _targetMode;
    private FrameworkElement? _autoBtn;
    private StackPanel? _targetNotes;
    private Button? _runBtn;
    // Saran nama tabel: daftar yang muncul tepat di bawah kursor
    private Popup? _acPopup;
    private StackPanel? _acList;
    private List<AcItem> _acItems = [];
    private int _acIndex;
    private Action<AcItem>? _acAccept;
    /// <summary>Isi editor tepat setelah saran dipilih: TextChanged untuk teks ini tidak membuka saran lagi.</summary>
    private string? _acInserted;
    private (double W, double H) _mono;
    private readonly Action _treeChanged;
    private bool _renderQueued, _treeQueued;
    /// <summary>Daftar pohon yang sedang tampil (digambar ulang sendiri saat hanya pohon yang berubah).</summary>
    private StackPanel? _treeList;

    public DatabasePage() : base("data", "db", "nav", "backup")
    {
        // Beberapa perubahan beruntun → satu kali gambar ulang
        _wsChanged = () =>
        {
            if (_renderQueued) return;
            _renderQueued = true;
            DispatcherQueue.TryEnqueue(() => { _renderQueued = false; _treeQueued = false; RenderWorkspace(); });
        };
        _treeChanged = () =>
        {
            if (_treeQueued || _renderQueued) return;
            _treeQueued = true;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!_treeQueued) return;
                _treeQueued = false;
                // Hanya pohon yang digambar ulang (editor & grid hasil tetap)
                if (_ws != null && _treeList != null && _treeList.XamlRoot != null) RefreshTreeList(_ws, _treeList);
                else RenderWorkspace();
            });
        };
        _targetChanged = () => DispatcherQueue.TryEnqueue(UpdateTargetUi);
        Unloaded += (_, _) => { if (_ws != null) { _ws.Changed -= _wsChanged; _ws.TreeChanged -= _treeChanged; _ws.SqlTargetChanged -= _targetChanged; } _adviceTimer?.Stop(); HideAutocomplete(); };
        Render();
    }

    protected override void Render()
    {
        if (_ws != M.DbWorkspace)
        {
            if (_ws != null) { _ws.Changed -= _wsChanged; _ws.TreeChanged -= _treeChanged; _ws.SqlTargetChanged -= _targetChanged; }
            _ws = M.DbWorkspace;
            _treeList = null;
            if (_ws != null) { _ws.Changed += _wsChanged; _ws.TreeChanged += _treeChanged; _ws.SqlTargetChanged += _targetChanged; }
        }
        if (_ws == null) RenderList(); else RenderWorkspace();
    }

    // MARK: Daftar koneksi

    private static Border EngineBadge(DbPreset p, double size = 40) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.26), Background = Theme.TintGradient(p.Color),
        Child = new TextBlock { Text = p.Abbr, FontSize = size * 0.36, FontWeight = FontWeights.Bold, Foreground = Theme.TintFg(p.Color), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
    };

    private void RenderList()
    {
        Children.Clear();
        var header = Ui.Header("Database", L.T("PostgreSQL, MySQL, SQL Server, SQLite, Redis, MongoDB, ClickHouse — langsung atau lewat tunnel SSH."),
            Ui.Primary(L.T("Koneksi Baru"), G.Add, () => _ = PickEngine()));
        var col = Ui.Col(22, header);
        if (M.Databases.Length == 0)
            col.Children.Add(Ui.EmptyState(G.Database, L.T("Belum ada koneksi database"), L.T("Simpan koneksi database (password ikut terenkripsi di vault), lalu jelajahi tabelnya seperti phpMyAdmin."),
                Ui.Primary(L.T("Koneksi Baru"), G.Add, () => _ = PickEngine())));
        else
        {
            var rep = new ItemsRepeater
            {
                Layout = new UniformGridLayout { MinItemWidth = 280, MinItemHeight = 160, MinColumnSpacing = 14, MinRowSpacing = 14, ItemsStretch = UniformGridLayoutItemsStretch.Fill },
                ItemsSource = M.Databases.Select((c, i) => (object)Card(c, i)).ToList()
            };
            col.Children.Add(rep);
        }
        Children.Add(Ui.Scroll(col));
    }

    private FrameworkElement Card(DbConnection c, int index)
    {
        var p = DbPreset.Find(c);
        var where = c.Engine == DbEngine.Sqlite ? c.FilePath : (M.HideAddresses && c.Host != "127.0.0.1" && c.Host != "localhost" ? "••••••••" : c.Host) + (c.Port > 0 ? $":{c.Port}" : "");
        var tunnel = M.HostById(c.SshHostId);
        var info = Ui.Col(3, Ui.Text(c.Title(), 15, FontWeights.SemiBold), Ui.Text(p.Name, 11.5, fg: Theme.Text2));
        UIElement? backup = null;
        if (DjieCoreMethods.BackupSupported(c.Engine))
        {
            var sched = M.Backups.Schedule(c.Id);
            backup = M.Backups.Jobs.ContainsKey(c.Id)
                ? new ProgressRing { Width = 16, Height = 16, IsActive = true, Margin = new Thickness(6) }
                : Ui.IconBtn(sched.Frequency != "off" ? "\uE823" : G.Download, sched.Frequency != "off" ? L.T("Backup terjadwal") : L.T("Backup & restore"),
                    () => new BackupDialog(c).Show(), sched.LastError != null ? Theme.Brush(Theme.Red) : sched.Frequency != "off" ? Theme.Brush(Theme.Accent) : null);
        }
        var top = Ui.Columns("Auto,*,Auto", 12, EngineBadge(p), info, Ui.Row(2, backup,
            Ui.IconBtn(G.Edit, "Edit", () => _ = Editor(c)),
            Ui.IconBtn(G.Delete, L.T("Hapus"), async () => { if (await Ui.Confirm(L.T("Hapus koneksi “{}”?", c.Title()), L.T("Koneksi dan password-nya dihapus dari vault."))) M.Delete(c); }, Theme.Brush("#E5484D"))));
        var meta = Ui.Col(4,
            Ui.Row(6, Ui.Icon(c.Engine == DbEngine.Sqlite ? G.Document : G.Globe, 11, Theme.Text3), Ui.Text(where, 11.5, fg: Theme.Text2, mono: true)),
            tunnel != null ? Ui.Row(6, Ui.Icon(G.Forward, 11, Theme.Text3), Ui.Text(L.T("Tunnel SSH lewat {}", tunnel.Title()), 11.5, fg: Theme.Text2)) : null,
            string.IsNullOrEmpty(c.Database) ? null : Ui.Row(6, Ui.Icon(G.Database, 11, Theme.Text3), Ui.Text(c.Database, 11.5, fg: Theme.Text2)));
        var open = Ui.Primary(L10n.English ? "Open" : "Buka", G.Bolt, () => _ = M.OpenDatabase(c)).With(b => b.HorizontalAlignment = HorizontalAlignment.Stretch);
        var card = Ui.HoverCard(Ui.Col(12, top, meta, open), 16, 16);
        card.DoubleTapped += (_, _) => _ = M.OpenDatabase(c);
        Ui.HoverLift(card);
        Ui.StaggerIn(card, index);
        return card;
    }

    private async Task PickEngine()
    {
        ContentDialog? d = null;
        var grid = new ItemsRepeater
        {
            Layout = new UniformGridLayout { MinItemWidth = 168, MinItemHeight = 64, MinColumnSpacing = 8, MinRowSpacing = 8, ItemsStretch = UniformGridLayoutItemsStretch.Fill },
            ItemsSource = DbPreset.All.Select(p =>
            {
                var row = Ui.Columns("Auto,*", 10, EngineBadge(p, 34), Ui.Col(1, Ui.Text(p.Name, 12.5, FontWeights.SemiBold), Ui.Text(L.T(p.Hint), 10.5, fg: Theme.Text2)));
                var b = Ui.Plain(row, () => { d?.Hide(); _ = Editor(DbExt.Blank(p)); }, new Thickness(10));
                b.Background = Theme.Card; b.BorderBrush = Theme.CardStroke; b.BorderThickness = new Thickness(1); b.CornerRadius = new CornerRadius(10);
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                return (object)b;
            }).ToList()
        };
        var content = new ScrollViewer { Content = grid, Height = 420, Width = 560 };
        d = Ui.Dialog(L.T("Pilih database"), content, null);
        d.Resources["ContentDialogMaxWidth"] = 640.0;
        await d.ShowAsync();
    }

    private async Task Editor(DbConnection original)
    {
        var c = original;
        var p = DbPreset.Find(c);
        var label = Ui.Field(L.T("Nama (mis. DB produksi)"), c.Label);
        var file = Ui.Field(L.T("Path file .sqlite / .db"), c.FilePath, mono: true);
        var pickFile = Ui.Secondary(L.T("Pilih…"), null, async () =>
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.Window!.Hwnd);
            picker.FileTypeFilter.Add("*");
            var f = await picker.PickSingleFileAsync();
            if (f != null) { file.Text = f.Path; if (label.Text.Length == 0) label.Text = Path.GetFileNameWithoutExtension(f.Name); }
        });
        var host = Ui.Field(c.Engine == DbEngine.Mongodb ? L.T("Host atau URI mongodb+srv://") : "Host", c.Host, mono: true);
        var port = Ui.Number(c.Port, 0, 65535, 100);
        var user = Ui.Field("Username", c.Username);
        var pass = new PasswordBox { PlaceholderText = "Password", Password = c.Password ?? "", PasswordRevealMode = PasswordRevealMode.Peek };
        var db = Ui.Field(c.Engine == DbEngine.Redis ? L.T("Nomor database (0–15)") : L.T("Database (kosong = semua)"), c.Database);
        var tls = new ToggleSwitch { IsOn = c.Tls, OnContent = "TLS / SSL", OffContent = "TLS / SSL" };
        var tunnel = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        tunnel.Items.Add(new ComboBoxItem { Content = L.T("Tanpa tunnel — koneksi langsung"), Tag = "" });
        foreach (var h in M.Hosts) tunnel.Items.Add(new ComboBoxItem { Content = L.T("Lewat {}", h.Title()), Tag = h.Id });
        tunnel.SelectedItem = tunnel.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == (c.SshHostId ?? "")) ?? tunnel.Items[0];
        var tunnelNote = Ui.Secondary(L.T("Host & port di atas dilihat dari sisi server SSH, biasanya 127.0.0.1."), 11.5, true);
        void UpdateNote() => tunnelNote.Visibility = string.IsNullOrEmpty((tunnel.SelectedItem as ComboBoxItem)?.Tag as string) ? Visibility.Collapsed : Visibility.Visible;
        tunnel.SelectionChanged += (_, _) => UpdateNote();
        UpdateNote();
        var result = new InfoBar { IsOpen = false, IsClosable = false };
        var testing = new ProgressRing { Width = 14, Height = 14, IsActive = false };

        DbConnection Current() => c with
        {
            Label = label.Text.Trim(), FilePath = file.Text.Trim(), Host = host.Text.Trim(),
            Port = (ushort)(double.IsNaN(port.Value) ? 0 : port.Value), Username = user.Text.Trim(),
            Password = pass.Password.Length == 0 ? null : pass.Password, Database = db.Text.Trim(), Tls = tls.IsOn,
            SshHostId = (tunnel.SelectedItem as ComboBoxItem)?.Tag is string s && s.Length > 0 ? s : null,
        };

        var test = Ui.Secondary(L.T("Tes koneksi"), G.Forward, async () =>
        {
            testing.IsActive = true;
            try
            {
                var x = Current();
                var s = await DbSession.Connect(x, M.SshTarget(x.SshHostId));
                int n = 0;
                try { n = (await s.Tables()).Length; } catch { }
                result.Severity = InfoBarSeverity.Success;
                result.Message = L.T("Berhasil tersambung — {} tabel/koleksi/key ditemukan", n);
            }
            catch (Exception e)
            {
                result.Severity = InfoBarSeverity.Warning;
                result.Message = Errors.Text(e);
            }
            result.IsOpen = true;
            testing.IsActive = false;
        });

        var col = Ui.Col(10, Ui.Row(10, EngineBadge(p, 30), Ui.Text(p.Name, 14, FontWeights.SemiBold)), label);
        if (c.Engine == DbEngine.Sqlite) col.Children.Add(Ui.Columns("*,Auto", 8, file, pickFile));
        else
        {
            col.Children.Add(Ui.Columns("*,Auto", 8, host, port));
            if (c.Engine != DbEngine.Redis || true) col.Children.Add(Ui.Columns("*,*", 8, user, pass));
            col.Children.Add(db);
            col.Children.Add(tls);
            col.Children.Add(Ui.Card(Ui.Col(6, Ui.Text(L.T("Tunnel SSH"), 12, FontWeights.SemiBold), tunnel, tunnelNote), 12, 10));
        }
        col.Children.Add(result);
        col.Children.Add(Ui.Row(8, test, testing));
        col.Width = 480;
        var d = Ui.Dialog(string.IsNullOrEmpty(original.Id) ? L.T("Koneksi baru") : L.T("Edit koneksi"), new ScrollViewer { Content = col, MaxHeight = 560 }, L.T("Simpan & Buka"));
        d.SecondaryButtonText = L.T("Simpan");
        var r = await d.ShowAsync();
        if (r == ContentDialogResult.None) return;
        var saved = Current();
        if (saved.Label.Length == 0) saved = saved with { Label = saved.Title() };
        M.Save(saved);
        if (r == ContentDialogResult.Primary)
        {
            var conn = string.IsNullOrEmpty(original.Id)
                ? M.Databases.LastOrDefault(x => x.Label == saved.Label && x.Engine == saved.Engine)
                : M.Databases.FirstOrDefault(x => x.Id == original.Id);
            if (conn != null) await M.OpenDatabase(conn);
        }
    }

    // MARK: Workspace

    private void RenderWorkspace()
    {
        var ws = _ws;
        if (ws == null) { RenderList(); return; }
        HideAutocomplete();
        Children.Clear();
        _treeList = null;
        if (ws.State == DbWorkspace.Status.Connecting)
        {
            Children.Add(Ui.Col(12, new ProgressRing { IsActive = true, Width = 34, Height = 34 }, Ui.Secondary(L.T("Menyambung ke {}…", ws.Conn.Title())))
                .With(c => { c.HorizontalAlignment = HorizontalAlignment.Center; c.VerticalAlignment = VerticalAlignment.Center; }));
            return;
        }
        if (ws.State == DbWorkspace.Status.Failed)
        {
            var col = Ui.Col(12,
                Ui.Icon(G.Warning, 34, Theme.Brush(Theme.Orange)).With(i => i.HorizontalAlignment = HorizontalAlignment.Center),
                Ui.Text(L.T("Gagal tersambung"), 18, FontWeights.Bold).With(t => t.HorizontalAlignment = HorizontalAlignment.Center),
                Ui.Secondary(ws.FailMessage ?? "", 13, true).With(t => { t.MaxWidth = 480; t.TextAlignment = TextAlignment.Center; t.HorizontalAlignment = HorizontalAlignment.Center; }),
                Ui.Row(8, Ui.Primary(L.T("Coba lagi"), G.Refresh, () => _ = ws.Connect(M.SshTarget(ws.Conn.SshHostId))), Ui.Secondary(L.T("Kembali"), null, M.CloseDatabase))
                    .With(r => r.HorizontalAlignment = HorizontalAlignment.Center));
            col.HorizontalAlignment = HorizontalAlignment.Center;
            col.VerticalAlignment = VerticalAlignment.Center;
            Children.Add(col);
            return;
        }
        var main = Main(ws);
        // Daftar database & tabel di kiri bisa disembunyikan (diingat antar sesi)
        var g = Settings.Bool(Settings.DbShowTree, true) ? Ui.Columns("268,*", 0, Tree(ws), main) : Ui.Columns("*", 0, main);
        Children.Add(g);
    }

    private UIElement Tree(DbWorkspace ws)
    {
        var p = DbPreset.Find(ws.Conn);
        var head = Ui.Columns("Auto,*,Auto", 10, EngineBadge(p, 30), Ui.Col(1, Ui.Text(ws.Conn.Title(), 13, FontWeights.SemiBold), Ui.Text(p.Name, 10.5, fg: Theme.Text2)),
            Ui.IconBtn(G.Close, L.T("Tutup koneksi"), M.CloseDatabase, size: 10));
        var list = Ui.Col(1);
        var search = new TextBox { PlaceholderText = ws.ObjectFolders.Length > 0 ? L.T("Cari tabel, view, SP...") : L.T("Cari tabel…"), Text = _treeFilter };
        search.TextChanged += (_, _) => { _treeFilter = search.Text; RefreshTreeList(ws, list); };
        RefreshTreeList(ws, list);
        _treeList = list;
        var root = Ui.Rows("Auto,Auto,*", 10, head, search, new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        root.Padding = new Thickness(12);
        return new Border { Child = root, Background = Theme.Panel, BorderBrush = Theme.Ink(0.07), BorderThickness = new Thickness(0, 0, 1, 0) };
    }

    private void RefreshTreeList(DbWorkspace ws, StackPanel list)
    {
        list.Children.Clear();
        list.Children.Add(Ui.Caps("Database").With(t => t.Margin = new Thickness(8, 4, 0, 4)));
        foreach (var db in ws.UserDatabases) AddDbNode(ws, list, db);
        var sys = ws.SystemDbs;
        if (sys.Count > 0)
        {
            var sysHead = Ui.Plain(Ui.Row(6, Ui.Icon(ws.ShowSystem ? G.ChevronDown : G.ChevronRight, 9, Theme.Text3), Ui.Caps(L.T("Sistem")), Ui.Pill(sys.Count.ToString())),
                () => { ws.ShowSystem = !ws.ShowSystem; RefreshTreeList(ws, list); }, new Thickness(8, 8, 8, 4));
            sysHead.HorizontalAlignment = HorizontalAlignment.Stretch;
            list.Children.Add(sysHead);
            if (ws.ShowSystem) foreach (var db in sys) AddDbNode(ws, list, db);
        }
    }

    private void AddDbNode(DbWorkspace ws, StackPanel list, string db)
    {
        var expanded = ws.Expanded.Contains(db);
        var tables = ws.DbTables.TryGetValue(db, out var t) ? t : null;
        var filter = _treeFilter.Trim();
        var shownTables = tables?.Where(x => Matches(filter, x.Schema, x.Name)).ToList();
        if (filter.Length > 0 && shownTables is not { Count: > 0 } && !AnyObjectMatch(ws, db, filter) && !db.Contains(filter, StringComparison.OrdinalIgnoreCase)) return;
        var selected = ws.SelectedDb == db && ws.SelectedTable == null;
        var chevron = Ui.IconBtn(expanded ? G.ChevronDown : G.ChevronRight, expanded ? (L10n.English ? "Collapse" : "Tutup") : (L10n.English ? "Expand" : "Buka"), () => _ = ws.Toggle(db), size: 9);
        chevron.Padding = new Thickness(4);
        var count = tables != null ? Ui.Text(tables.Length.ToString(), 10, FontWeights.SemiBold, Theme.Text2) : ws.LoadingDbs.Contains(db) ? (UIElement)new ProgressRing { Width = 10, Height = 10, IsActive = true } : null;
        var label = Ui.Plain(Ui.Columns("Auto,*,Auto", 7, Ui.Icon(G.Database, 12, Theme.Brush(selected ? Theme.Accent : "#F97316")),
            Ui.Text(db, 12.5, selected ? FontWeights.SemiBold : FontWeights.Normal), count), () => _ = ws.SelectDatabase(db), new Thickness(6, 5, 8, 5));
        label.HorizontalAlignment = HorizontalAlignment.Stretch;
        label.Background = selected ? Theme.Brush(Theme.Accent, 0.12) : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        if (ws.ActiveDatabase == db) ToolTipService.SetToolTip(label, L.T("Database aktif"));
        list.Children.Add(Ui.Columns("Auto,*", 0, chevron, label));
        if (!expanded || shownTables == null) return;
        // Engine SQL: folder ala SSMS (Tables, Views, Programmability, …)
        if (ws.ObjectFolders.Length > 0)
        {
            AddFolders(ws, list, db, tables!, filter);
            return;
        }
        if (shownTables.Count == 0)
        {
            list.Children.Add(Ui.Text(L.T("Tidak ada tabel"), 11, fg: Theme.Text3).With(x => x.Margin = new Thickness(40, 2, 0, 4)));
            return;
        }
        foreach (var table in shownTables.Take(800))
        {
            var sel = ws.SelectedDb == db && ws.SelectedTable?.Name == table.Name && ws.SelectedTable?.Schema == table.Schema;
            var row = Ui.Columns("Auto,*,Auto", 7, Ui.Icon(table.IsView ? G.Eye : G.Table, 11, sel ? Theme.AccentBrush : Theme.Text2),
                Ui.Text(table.Name, 12, sel ? FontWeights.SemiBold : FontWeights.Normal, sel ? Theme.Text : Theme.Text2),
                table.RowsText() is { } rt ? Ui.Text(rt, 10, fg: Theme.Text3) : null);
            var b = Ui.Plain(row, () => _ = ws.OpenTable(table, db), new Thickness(30, 4, 8, 4));
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.Background = sel ? Theme.Brush(Theme.Accent, 0.12) : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            list.Children.Add(b);
        }
    }

    // MARK: Folder objek ala SSMS

    private const string FolderGlyph = "";

    private static string KindGlyph(DbObjectKind k) => k switch
    {
        DbObjectKind.Table => G.Table,
        DbObjectKind.View => G.Eye,
        DbObjectKind.Procedure => "",
        DbObjectKind.Function or DbObjectKind.ScalarFunction => "",
        DbObjectKind.TableFunction => "",
        DbObjectKind.AggregateFunction => "",
        DbObjectKind.DatabaseTrigger => "",
        DbObjectKind.Assembly => "",
        DbObjectKind.UserDataType => "",
        DbObjectKind.UserTableType => "",
        DbObjectKind.Rule => "",
        DbObjectKind.Default => "",
        DbObjectKind.PlanGuide => "",
        DbObjectKind.Sequence => "",
        _ => G.Code,
    };

    private static string KindTint(DbObjectKind k) => k switch
    {
        DbObjectKind.View => "#0EA5E9",
        DbObjectKind.Procedure => "#8B5CF6",
        DbObjectKind.Function or DbObjectKind.ScalarFunction or DbObjectKind.TableFunction or DbObjectKind.AggregateFunction => "#10B981",
        DbObjectKind.DatabaseTrigger => "#F59E0B",
        DbObjectKind.Sequence => "#EC4899",
        _ => "#64748B",
    };

    /// <summary>Nama folder seperti di SSMS (tidak diterjemahkan).</summary>
    private static string FolderTitle(DbWorkspace ws, DbFolder f) => f switch
    {
        DbFolder.Tables => "Tables",
        DbFolder.Views => "Views",
        DbFolder.Procedures => ws.Conn.Engine == DbEngine.Sqlserver ? "Stored Procedures" : "Procedures",
        DbFolder.Functions => "Functions",
        DbFolder.TableFunctions => "Table-valued Functions",
        DbFolder.ScalarFunctions => "Scalar-valued Functions",
        DbFolder.AggregateFunctions => "Aggregate Functions",
        DbFolder.DatabaseTriggers => "Database Triggers",
        DbFolder.Assemblies => "Assemblies",
        DbFolder.UserDataTypes => "User-Defined Data Types",
        DbFolder.UserTableTypes => "User-Defined Table Types",
        DbFolder.Rules => "Rules",
        DbFolder.Defaults => "Defaults",
        DbFolder.PlanGuides => "Plan Guides",
        DbFolder.Sequences => "Sequences",
        _ => f.ToString(),
    };

    /// <summary>Nama berskema untuk tampilan (dbo.nama); MySQL/SQLite tanpa schema (schema = database).</summary>
    private static string ShownName(DbWorkspace ws, string schema, string name) =>
        schema.Length == 0 || ws.Conn.Engine is DbEngine.Mysql or DbEngine.Mariadb or DbEngine.Sqlite or DbEngine.Clickhouse ? name : $"{schema}.{name}";

    private static bool Matches(string filter, string schema, string name) =>
        filter.Length == 0 || name.Contains(filter, StringComparison.OrdinalIgnoreCase) || $"{schema}.{name}".Contains(filter, StringComparison.OrdinalIgnoreCase);

    /// <summary>Objek yang cocok dengan kotak cari di folder yang sudah dimuat (untuk menyaring database).</summary>
    private static bool AnyObjectMatch(DbWorkspace ws, string db, string filter) =>
        ws.FolderItems.Any(kv => kv.Key.StartsWith(db + "|", StringComparison.Ordinal) && kv.Value.Any(o => Matches(filter, o.Schema, o.Name)));

    private void AddFolders(DbWorkspace ws, StackPanel list, string db, DbTable[] tables, string filter)
    {
        var f = ws.ObjectFolders;
        Folder(ws, list, db, DbFolder.Tables, 1, tables.Where(t => !t.IsView).ToList(), filter);
        if (f.Contains(DbFolder.Views)) Folder(ws, list, db, DbFolder.Views, 1, tables.Where(t => t.IsView).ToList(), filter);
        if (ws.Conn.Engine != DbEngine.Sqlserver)
        {
            if (f.Contains(DbFolder.Functions)) Folder(ws, list, db, DbFolder.Functions, 1, null, filter);
            if (f.Contains(DbFolder.Procedures)) Folder(ws, list, db, DbFolder.Procedures, 1, null, filter);
            return;
        }
        // SQL Server: Programmability seperti SSMS
        if (!Group(ws, list, db, "Programmability", "Programmability", 1, filter,
                [DbFolder.Procedures, DbFolder.TableFunctions, DbFolder.ScalarFunctions, DbFolder.AggregateFunctions, DbFolder.DatabaseTriggers,
                 DbFolder.Assemblies, DbFolder.UserDataTypes, DbFolder.UserTableTypes, DbFolder.Rules, DbFolder.Defaults, DbFolder.PlanGuides, DbFolder.Sequences]))
            return;
        Folder(ws, list, db, DbFolder.Procedures, 2, null, filter);
        if (Group(ws, list, db, "FunctionsGroup", "Functions", 2, filter, [DbFolder.TableFunctions, DbFolder.ScalarFunctions, DbFolder.AggregateFunctions]))
        {
            Folder(ws, list, db, DbFolder.TableFunctions, 3, null, filter);
            Folder(ws, list, db, DbFolder.ScalarFunctions, 3, null, filter);
            Folder(ws, list, db, DbFolder.AggregateFunctions, 3, null, filter);
        }
        Folder(ws, list, db, DbFolder.DatabaseTriggers, 2, null, filter);
        Folder(ws, list, db, DbFolder.Assemblies, 2, null, filter);
        if (Group(ws, list, db, "TypesGroup", "Types", 2, filter, [DbFolder.UserDataTypes, DbFolder.UserTableTypes]))
        {
            Folder(ws, list, db, DbFolder.UserDataTypes, 3, null, filter);
            Folder(ws, list, db, DbFolder.UserTableTypes, 3, null, filter);
        }
        Folder(ws, list, db, DbFolder.Rules, 2, null, filter);
        Folder(ws, list, db, DbFolder.Defaults, 2, null, filter);
        Folder(ws, list, db, DbFolder.PlanGuides, 2, null, filter);
        Folder(ws, list, db, DbFolder.Sequences, 2, null, filter);
    }

    private static Thickness Indent(int level, double right = 8) => new(10 + level * 16, 4, right, 4);

    /// <summary>Folder grup (Programmability, Functions, Types). Mengembalikan true bila isinya perlu digambar.
    /// Saat mencari: grup ikut terbuka bila ada folder di dalamnya yang punya objek cocok.</summary>
    private bool Group(DbWorkspace ws, StackPanel list, string db, string key, string title, int level, string filter, DbFolder[] inside)
    {
        var open = ws.OpenFolders.Contains(DbWorkspace.FolderKey(db, key));
        if (filter.Length > 0)
        {
            var hit = inside.Any(f => ws.FolderItems.TryGetValue(DbWorkspace.FolderKey(db, f.ToString()), out var items) && items.Any(o => Matches(filter, o.Schema, o.Name)));
            if (!hit) return false;
            open = true;
        }
        // Jumlah grup = jumlah isi folder di dalamnya (bila semua sudah diketahui)
        ulong total = 0;
        var known = true;
        foreach (var f in inside)
        {
            var (n, _) = ws.FolderCount(db, f);
            if (n is { } v) total += v; else known = false;
        }
        var label = title + (key != "Programmability" && known ? $" ({total})" : "");
        var row = Ui.Columns("Auto,Auto,*", 6, Ui.Icon(open ? G.ChevronDown : G.ChevronRight, 8, Theme.Text3), Ui.Icon(FolderGlyph, 12, Theme.Brush("#EAB308")),
            Ui.Text(label, 12, fg: Theme.Text2));
        var b = Ui.Plain(row, () => _ = ws.ToggleFolder(db, key, null), Indent(level));
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        list.Children.Add(b);
        return open;
    }

    /// <summary>Satu folder objek: judul + jumlah (atau keterangan "tidak ada akses"), lalu isinya bila terbuka.
    /// <paramref name="tables"/> diisi untuk Tables/Views (dari daftar tabel yang sudah dimuat).</summary>
    private void Folder(DbWorkspace ws, StackPanel list, string db, DbFolder folder, int level, List<DbTable>? tables, string filter)
    {
        var key = DbWorkspace.FolderKey(db, folder.ToString());
        var open = ws.OpenFolders.Contains(key);
        // Tables terbuka sejak awal (seperti tampilan sebelumnya), sampai ditutup sendiri
        if (folder == DbFolder.Tables && !ws.OpenFolders.Contains(key + "!closed")) open = true;
        DbObject[]? items = tables == null && ws.FolderItems.TryGetValue(key, out var it) ? it : null;
        if (filter.Length > 0)
        {
            var any = tables?.Any(t => Matches(filter, t.Schema, t.Name)) ?? items?.Any(o => Matches(filter, o.Schema, o.Name)) ?? false;
            if (!any) return;
            open = true;
        }
        var (count, error) = ws.FolderCount(db, folder);
        var loading = ws.LoadingFolders.Contains(key);
        var title = FolderTitle(ws, folder) + (count is { } n ? $" ({n:N0})" : "");
        UIElement? tail = loading ? new ProgressRing { Width = 10, Height = 10, IsActive = true } : null;
        var row = Ui.Columns("Auto,Auto,*,Auto", 6, Ui.Icon(open ? G.ChevronDown : G.ChevronRight, 8, Theme.Text3), Ui.Icon(FolderGlyph, 12, Theme.Brush("#EAB308")),
            Ui.Col(0, Ui.Text(title, 12, fg: Theme.Text2).With(t => t.TextTrimming = TextTrimming.CharacterEllipsis),
                error != null ? Ui.Text(error, 10.5, fg: Theme.Brush(Theme.Orange)).With(t => { t.TextTrimming = TextTrimming.CharacterEllipsis; ToolTipService.SetToolTip(t, error); }) : null),
            tail);
        var b = Ui.Plain(row, () =>
        {
            if (folder == DbFolder.Tables)
            {
                // Tables: kunci "!closed" menandai ditutup (default terbuka)
                var closedKey = DbWorkspace.FolderKey(db, "Tables!closed");
                if (!ws.OpenFolders.Remove(closedKey)) ws.OpenFolders.Add(closedKey);
                if (_treeList != null) RefreshTreeList(ws, _treeList); else RenderWorkspace();
                return;
            }
            _ = ws.ToggleFolder(db, folder.ToString(), folder);
        }, Indent(level));
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        list.Children.Add(b);
        if (!open) return;

        var childLevel = level + 1;
        if (tables != null)
        {
            var shown = tables.Where(t => Matches(filter, t.Schema, t.Name)).Take(800).ToList();
            if (shown.Count == 0) { list.Children.Add(Empty(childLevel)); return; }
            foreach (var t in shown) list.Children.Add(TableRow(ws, db, t, childLevel));
            return;
        }
        if (items == null)
        {
            if (error == null && !loading) _ = ws.LoadFolder(db, folder);
            return;
        }
        var objs = items.Where(o => Matches(filter, o.Schema, o.Name)).Take(800).ToList();
        if (objs.Count == 0) { list.Children.Add(Empty(childLevel)); return; }
        foreach (var o in objs) list.Children.Add(ObjectRow(ws, db, o, childLevel));
    }

    private static UIElement Empty(int level) => Ui.Text(L.T("Kosong"), 11, fg: Theme.Text3).With(x => x.Margin = new Thickness(10 + level * 16 + 18, 2, 0, 4));

    private UIElement TableRow(DbWorkspace ws, string db, DbTable table, int level)
    {
        var sel = ws.SelectedDb == db && ws.SelectedTable?.Name == table.Name && ws.SelectedTable?.Schema == table.Schema;
        var row = Ui.Columns("Auto,*,Auto", 7, Ui.Icon(table.IsView ? G.Eye : G.Table, 11, sel ? Theme.AccentBrush : table.IsView ? Theme.Brush(KindTint(DbObjectKind.View)) : Theme.Text2),
            Ui.Text(ShownName(ws, table.Schema, table.Name), 12, sel ? FontWeights.SemiBold : FontWeights.Normal, sel ? Theme.Text : Theme.Text2).With(t => t.TextTrimming = TextTrimming.CharacterEllipsis),
            !table.IsView && table.RowsText() is { } rt ? Ui.Text(rt, 10, fg: Theme.Text3) : null);
        var b = Ui.Plain(row, () => _ = ws.OpenTable(table, db), Indent(level));
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        b.Background = sel ? Theme.Brush(Theme.Accent, 0.12) : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        var obj = new DbObject(table.Schema, table.Name, table.IsView ? DbObjectKind.View : DbObjectKind.Table, null, null);
        if (table.IsView) b.DoubleTapped += (s, e) => { e.Handled = true; _ = OpenDefinition(ws, db, obj); };
        b.ContextFlyout = ObjectMenu(ws, db, obj);
        return b;
    }

    private UIElement ObjectRow(DbWorkspace ws, string db, DbObject o, int level)
    {
        var info = o.Params is { } p && p > 0 ? L.T("{} param", p) : o.Info;
        var row = Ui.Columns("Auto,*,Auto", 7, Ui.Icon(KindGlyph(o.Kind), 11, Theme.Brush(KindTint(o.Kind))),
            Ui.Text(ShownName(ws, o.Schema, o.Name), 12, fg: Theme.Text2).With(t => t.TextTrimming = TextTrimming.CharacterEllipsis),
            info != null ? Ui.Text(info, 10, fg: Theme.Text3).With(t => { t.MaxWidth = 90; t.TextTrimming = TextTrimming.CharacterEllipsis; }) : null);
        var b = Ui.Plain(row, () => { }, Indent(level));
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        ToolTipService.SetToolTip(b, L.T("{} — klik ganda untuk melihat definisi", ShownName(ws, o.Schema, o.Name)));
        b.DoubleTapped += (s, e) => { e.Handled = true; _ = OpenDefinition(ws, db, o); };
        b.ContextFlyout = ObjectMenu(ws, db, o);
        return b;
    }

    /// <summary>Menu klik kanan objek: Salin nama, lalu aksi sesuai jenis.</summary>
    private MenuFlyout ObjectMenu(DbWorkspace ws, string db, DbObject o)
    {
        var menu = new MenuFlyout();
        void Item(string text, string? glyph, Action a)
        {
            var i = new MenuFlyoutItem { Text = text };
            if (glyph != null) i.Icon = new FontIcon { Glyph = glyph, FontSize = 12 };
            i.Click += (s, e) => a();
            menu.Items.Add(i);
        }
        Item(L.T("Salin nama"), G.Copy, () =>
        {
            var name = ws.QuotedName(o.Schema, o.Name);
            Ui.CopyText(name);
            M.Flash(L.T("Disalin: {}", name));
        });
        async Task Script(DbScriptKind kind, bool run)
        {
            if (await ws.ObjectScript(db, o, kind) is not { } sql) return;
            await ws.PutInEditor(db, sql);
            if (run) await ws.Run();
        }
        switch (o.Kind)
        {
            case DbObjectKind.Table:
                Item("SELECT TOP 100", G.Table, () => _ = Script(DbScriptKind.SelectTop, true));
                break;
            case DbObjectKind.View:
                Item("SELECT TOP 100", G.Table, () => _ = Script(DbScriptKind.SelectTop, true));
                Item(L.T("Tampilkan definisi"), G.Code, () => _ = OpenDefinition(ws, db, o));
                break;
            case DbObjectKind.Procedure:
                Item(L.T("Tampilkan definisi"), G.Code, () => _ = OpenDefinition(ws, db, o));
                Item(L.T("Buat skrip EXEC"), "", () => _ = Script(DbScriptKind.Exec, false));
                break;
            case DbObjectKind.Function or DbObjectKind.ScalarFunction or DbObjectKind.TableFunction or DbObjectKind.AggregateFunction:
                Item(L.T("Tampilkan definisi"), G.Code, () => _ = OpenDefinition(ws, db, o));
                Item(L.T("Buat skrip panggilan"), "", () => _ = Script(DbScriptKind.Call, false));
                break;
            case DbObjectKind.Sequence:
                Item(L.T("Tampilkan definisi"), G.Code, () => _ = OpenDefinition(ws, db, o));
                Item("SELECT NEXT VALUE FOR", "", () => _ = Script(DbScriptKind.NextValue, false));
                break;
            default:
                Item(L.T("Tampilkan definisi"), G.Code, () => _ = OpenDefinition(ws, db, o));
                break;
        }
        return menu;
    }

    /// <summary>Definisi objek di tab SQL baru (tab database baru di bar atas, koneksi yang sama). Bisa disalin & diubah.</summary>
    private async Task OpenDefinition(DbWorkspace ws, string db, DbObject o)
    {
        if (await ws.ObjectDefinition(db, o) is not { } sql) return;
        var tab = ws.CloneWithSql(db, sql.Replace("\r\n", "\r").Replace('\n', '\r'));
        tab.Caption = ShownName(ws, o.Schema, o.Name);
        M.AddDbTab(tab);
    }

    private UIElement Main(DbWorkspace ws)
    {
        // Breadcrumb
        var crumbs = Ui.Row(6, Ui.Plain(Ui.Row(6, Ui.Icon(G.Server, 11, Theme.Text2), Ui.Text("Server", 12.5, fg: Theme.Text2)), ws.ShowServer, new Thickness(4)));
        if (ws.SelectedDb is { } sdb)
        {
            crumbs.Children.Add(Ui.Icon(G.ChevronRight, 9, Theme.Text3));
            crumbs.Children.Add(Ui.Plain(Ui.Row(6, Ui.Icon(G.Database, 11, Theme.Brush("#F97316")), Ui.Text(sdb, 12.5, ws.SelectedTable == null ? FontWeights.SemiBold : FontWeights.Normal)),
                () => _ = ws.SelectDatabase(sdb), new Thickness(4)));
        }
        if (ws.SelectedTable is { } st)
        {
            crumbs.Children.Add(Ui.Icon(G.ChevronRight, 9, Theme.Text3));
            crumbs.Children.Add(Ui.Row(6, Ui.Icon(st.IsView ? G.Eye : G.Table, 11, Theme.AccentBrush), Ui.Text(st.Name, 12.5, FontWeights.SemiBold)));
        }
        var showTree = Settings.Bool(Settings.DbShowTree, true);
        var treeBtn = Ui.IconBtn(showTree ? "\uE89F" : "\uE8A0", showTree ? L.T("Sembunyikan daftar tabel (Ctrl+Alt+S)") : L.T("Tampilkan daftar tabel (Ctrl+Alt+S)"), ToggleTree);
        var treeKey = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = Windows.System.VirtualKey.S, Modifiers = Windows.System.VirtualKeyModifiers.Control | Windows.System.VirtualKeyModifiers.Menu };
        treeKey.Invoked += (_, e) => { e.Handled = true; ToggleTree(); };
        treeBtn.KeyboardAccelerators.Add(treeKey);
        treeBtn.KeyboardAcceleratorPlacementMode = Microsoft.UI.Xaml.Input.KeyboardAcceleratorPlacementMode.Hidden;
        crumbs.Children.Insert(0, treeBtn);
        // Tombol tutup koneksi ada di kepala daftar tabel; saat daftar disembunyikan, tampilkan di sini
        if (!showTree) crumbs.Children.Insert(0, Ui.IconBtn(G.Back, L.T("Tutup koneksi"), M.CloseDatabase));
        var actions = Ui.Row(6,
            ws.Running ? new ProgressRing { Width = 16, Height = 16, IsActive = true } : null,
            Ui.IconBtn(G.Refresh, L.T("Muat ulang"), () => _ = ws.Refresh()),
            ws.ShownResult is { Columns.Length: > 0 } ? Ui.Secondary(L.T("Ekspor CSV"), G.Export, () => _ = ExportCsv(ws))
                .With(b => { if (ws.CurrentTab == DbWorkspace.Tab.Sql && ws.Results.Length > 1) ToolTipService.SetToolTip(b, L.T("Ekspor hasil yang aktif (grid yang terakhir diklik)")); }) : null);
        var top = Ui.Columns("*,Auto", 8, crumbs, actions);

        // Tab
        var tabs = Ui.Row(4);
        foreach (var t in ws.AvailableTabs)
        {
            var on = ws.CurrentTab == t;
            var b = Ui.Plain(Ui.Row(7, Ui.Icon(DbWorkspace.TabGlyph(t), 12, on ? Theme.AccentBrush : Theme.Text2), Ui.Text(DbWorkspace.TabTitle(t), 13, on ? FontWeights.SemiBold : FontWeights.Normal, on ? Theme.Text : Theme.Text2)),
                () => _ = ws.SetTab(t), new Thickness(12, 7, 12, 7));
            if (on) { b.Background = Theme.Ink(0.08); }
            tabs.Children.Add(b);
        }

        UIElement content = ws.CurrentTab switch
        {
            DbWorkspace.Tab.Browse => Browse(ws),
            DbWorkspace.Tab.Structure => ws.Structure is { } s ? new ResultGrid(s, 0, "Kunci", translateHeaders: true) : Loading(ws),
            DbWorkspace.Tab.Search => SearchForm(ws),
            DbWorkspace.Tab.Sql => Sql(ws),
            _ => ws.SelectedDb == null ? ServerOverview(ws) : DbOverview(ws),
        };
        var error = ws.Error is { } e ? new InfoBar { Severity = InfoBarSeverity.Error, Message = e, IsOpen = true, IsClosable = true }.With(i => i.Closed += (_, _) => ws.Error = null) : null;
        var root = Ui.Rows("Auto,Auto,Auto,*", 10, top, tabs, error, content);
        root.Padding = new Thickness(20, 14, 20, 16);
        return root;
    }

    private static UIElement Loading(DbWorkspace ws) => ws.Running
        ? new ProgressRing { IsActive = true, Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        : new Border();

    private UIElement Browse(DbWorkspace ws)
    {
        if (ws.Page is not { } page) return Loading(ws);
        var shown = (ulong)page.Rows.Length;
        var size = ws.PageSize;
        var total = ws.TotalRows;
        var id = new CultureInfo(L10n.English ? "en-US" : "id-ID");
        var range = shown == 0 ? L.T("0 baris") : L.T("Baris {}–{}", (ws.Offset + 1).ToString("N0", id), (ws.Offset + shown).ToString("N0", id));
        var rangeText = total is { } t ? L.T("{} dari {}", range, (ws.TotalIsEstimate ? "±" : "") + t.ToString("N0", id)) : range;
        var info = Ui.Row(6, Ui.Text(rangeText, 12.5, FontWeights.Medium), Ui.Text($"· {page.ElapsedMs} ms", 12, fg: Theme.Text2));
        var sizeBox = new ComboBox { MinWidth = 140 };
        foreach (var n in new uint[] { 25, 50, 100, 250, 500 }) sizeBox.Items.Add(new ComboBoxItem { Content = L.T("{} / halaman", n), Tag = n });
        sizeBox.SelectedItem = sizeBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (uint)i.Tag == size);
        sizeBox.SelectionChanged += (_, _) => { if (sizeBox.SelectedItem is ComboBoxItem { Tag: uint n } && n != ws.PageSize) _ = ws.SetPageSize(n); };
        var hasPrev = ws.Offset > 0;
        var hasNext = total is { } tt ? ws.Offset + shown < tt : shown == size;
        ulong lastOffset = total is { } t2 && t2 > 0 ? (t2 - 1) / size * size : ws.Offset;
        var pageNo = total is { } t3 ? $"{ws.Offset / size + 1} / {Math.Max(1, (t3 + size - 1) / size)}" : $"{ws.Offset / size + 1}";
        Button Nav(string g, string tip, bool en, Func<Task> a) => Ui.IconBtn(g, tip, () => _ = a()).With(b => b.IsEnabled = en);
        var pager = Ui.Row(2,
            Nav(G.First, L.T("Halaman pertama"), hasPrev, () => ws.GoToPage(0)),
            Nav(G.Prev, L.T("Sebelumnya"), hasPrev, () => ws.GoToPage(ws.Offset >= size ? ws.Offset - size : 0)),
            Ui.Text(pageNo, 12, fg: Theme.Text2).With(x => x.Margin = new Thickness(8, 0, 8, 0)),
            Nav(G.NextPage, L.T("Berikutnya"), hasNext, () => ws.GoToPage(ws.Offset + size)),
            Nav(G.Last, L.T("Halaman terakhir"), hasNext && total != null, () => ws.GoToPage(lastOffset)));
        var bar = Ui.Columns("*,Auto,Auto", 10, info, sizeBox, pager);
        UIElement grid = page.Rows.Length == 0 && page.Columns.Length > 0 && ws.IsFiltered
            ? Ui.Secondary(L.T("Tidak ada baris yang cocok"), 13).With(x => { x.HorizontalAlignment = HorizontalAlignment.Center; x.VerticalAlignment = VerticalAlignment.Center; })
            : new ResultGrid(page, ws.Offset);
        return ws.Conn.Engine.IsSql()
            ? Ui.Rows("Auto,Auto,*", 10, BrowseBar(ws), bar, grid)
            : Ui.Rows("Auto,*", 10, bar, grid);
    }

    private void ToggleTree()
    {
        Settings.Set(Settings.DbShowTree, !Settings.Bool(Settings.DbShowTree, true));
        RenderWorkspace();
    }

    /// <summary>Cari cepat di semua kolom + keterangan filter aktif.</summary>
    private UIElement BrowseBar(DbWorkspace ws)
    {
        var box = new TextBox { PlaceholderText = L.T("Cari di tabel ini (semua kolom) — Enter"), Text = ws.QuickSearch, Width = 320 };
        box.TextChanged += (_, _) => ws.QuickSearch = box.Text;
        box.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; _ = ws.SubmitQuickSearch(); } };
        var left = Ui.Row(10, box);
        if (ws.IsFiltered)
        {
            var summary = Ui.Text(ws.FilterSummary, 12.5, fg: Theme.Text2).With(t => { t.TextTrimming = TextTrimming.CharacterEllipsis; t.MaxWidth = 420; });
            left.Children.Add(Ui.Row(6, Ui.Icon(G.Filter, 12, Theme.AccentBrush), summary,
                Ui.Plain(Ui.Text(L.T("Hapus filter"), 12.5, fg: Theme.AccentBrush), () => _ = ws.ClearFilters(), new Thickness(4))));
        }
        var perColumn = Ui.Plain(Ui.Row(6, Ui.Icon(G.Search, 12, Theme.Text2), Ui.Text(L.T("Cari per kolom"), 12.5, fg: Theme.Text2)),
            () => _ = ws.SetTab(DbWorkspace.Tab.Search), new Thickness(6, 4, 6, 4));
        return Ui.Columns("*,Auto", 10, left, perColumn);
    }

    /// <summary>Tab "Cari" ala phpMyAdmin: satu baris per kolom — operator & nilai — lalu Kirim.</summary>
    private UIElement SearchForm(DbWorkspace ws)
    {
        if (ws.SearchForm.Count == 0) return Loading(ws);
        const string cols = "170,120,170,*";
        var list = Ui.Col(0);
        list.Children.Add(Ui.Columns(cols, 12, Ui.Caps(L.T("Kolom")), Ui.Caps(L.T("Jenis")), Ui.Caps("Operator"), Ui.Caps(L.T("Nilai")))
            .With(g => g.Padding = new Thickness(14, 10, 14, 8)));
        var count = Ui.Text("", 12.5, fg: Theme.Text2);
        void UpdateCount()
        {
            var n = ws.SearchForm.Count(f => f.IsActive);
            count.Text = n == 0 ? L.T("Belum ada syarat — Kirim menampilkan semua baris") : L.T("{} syarat", n);
        }
        foreach (var f in ws.SearchForm)
        {
            var op = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (var o in f.Ops) op.Items.Add(o);
            op.SelectedItem = f.Op;
            var value = Ui.Field(Placeholder(f), f.Value, mono: true);
            value.IsEnabled = f.NeedsValue;
            op.SelectionChanged += (_, _) =>
            {
                f.Op = op.SelectedItem as string ?? "=";
                value.IsEnabled = f.NeedsValue;
                value.PlaceholderText = Placeholder(f);
                UpdateCount();
            };
            value.TextChanged += (_, _) => { f.Value = value.Text; UpdateCount(); };
            value.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; _ = ws.SubmitSearch(); } };
            var row = Ui.Columns(cols, 12,
                Ui.Text(f.Column, 13, FontWeights.SemiBold).With(t => t.TextTrimming = TextTrimming.CharacterEllipsis),
                Ui.Text(f.Type, 12, fg: Theme.Text2).With(t => { t.FontFamily = Theme.MonoFont; t.TextTrimming = TextTrimming.CharacterEllipsis; }),
                op, value);
            row.Padding = new Thickness(14, 5, 14, 5);
            list.Children.Add(new Border { Height = 1, Background = Theme.Ink(0.06) });
            list.Children.Add(row);
        }
        UpdateCount();
        var card = new Border { Child = list, Background = Theme.Card, BorderBrush = Theme.CardStroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12) };
        var hint = Ui.Row(8, Ui.Icon(G.Search, 12, Theme.Text2), Ui.Secondary(L.T("Kueri dengan contoh — isi kolom yang ingin dicari, kosongkan sisanya. Wildcard: %"), 12.5));
        var reset = Ui.Secondary("Reset", null, () => { foreach (var f in ws.SearchForm) f.Value = ""; RenderWorkspace(); });
        var send = Ui.Primary(L.T("Kirim"), G.Search, () => _ = ws.SubmitSearch());
        var footer = Ui.Columns("*,Auto,Auto", 8, count, reset, send);
        return Ui.Rows("Auto,*,Auto", 12, hint, Ui.Scroll(card, 0), footer);
    }

    private static string Placeholder(DbWorkspace.SearchField f) => f.Op switch
    {
        "IN (...)" or "NOT IN (...)" => L.T("nilai1, nilai2, …"),
        "BETWEEN" or "NOT BETWEEN" => L.T("awal, akhir"),
        "LIKE" or "NOT LIKE" => L.T("mis. abc%"),
        _ => f.NeedsValue ? "" : "—",
    };

    private UIElement Sql(DbWorkspace ws)
    {
        HideAutocomplete();
        _dbBtn = null; _dbName = null; _hint = null; _catalogRing = null; _targetMode = null; _autoBtn = null; _targetNotes = null; _runBtn = null;
        _acPopup = null; _acList = null;
        var box = new TextBox
        {
            PlaceholderText = ws.Conn.Engine.Placeholder(), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            FontFamily = Theme.MonoFont, FontSize = 13, IsSpellCheckEnabled = false
        };
        // Teks diisi SETELAH AcceptsReturn = true: TextBox yang masih satu baris memotong teks di baris pertama
        // (baris kedua dst. hilang dari editor setiap kali tab SQL digambar ulang, mis. setelah Run)
        box.Text = ws.Query;
        ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        FitEditor(box);
        box.SizeChanged += (s, e) => { if (e.PreviousSize.Width != e.NewSize.Width) FitEditor(box); };
        box.TextChanged += (_, _) =>
        {
            ws.Query = box.Text;
            FitEditor(box);
            if (ws.UsesSqlTarget) RestartAdviceTimer();
            if (_acInserted != null && _acInserted == box.Text) { _acInserted = null; HideAutocomplete(); return; }
            _acInserted = null;
            UpdateAutocomplete(ws, box);
        };
        // Jalankan query: F5 (seperti SSMS) atau Ctrl+Enter. ScopeOwner diisi di bawah supaya F5
        // hanya aktif selama fokus ada di area tab SQL, bukan di tab terminal yang sedang terbuka.
        var accelerators = new List<Microsoft.UI.Xaml.Input.KeyboardAccelerator>();
        foreach (var (key, mods) in new[]
                 {
                     (Windows.System.VirtualKey.F5, Windows.System.VirtualKeyModifiers.None),
                     (Windows.System.VirtualKey.Enter, Windows.System.VirtualKeyModifiers.Control),
                 })
        {
            var acc = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = key, Modifiers = mods };
            acc.Invoked += (s, e) => { e.Handled = true; _ = RunSql(ws); };
            box.KeyboardAccelerators.Add(acc);
            accelerators.Add(acc);
        }
        box.KeyboardAcceleratorPlacementMode = Microsoft.UI.Xaml.Input.KeyboardAcceleratorPlacementMode.Hidden;
        // Daftar saran terbuka: Tab/Enter memilih, panah menggeser, Esc menutup (Ctrl+Enter tetap menjalankan query)
        box.PreviewKeyDown += (_, e) =>
        {
            if (_acPopup is not { IsOpen: true } || _acItems.Count == 0) return;
            switch (e.Key)
            {
                case Windows.System.VirtualKey.Enter when Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down):
                    HideAutocomplete(); break;
                case Windows.System.VirtualKey.Tab:
                case Windows.System.VirtualKey.Enter:
                    e.Handled = true; _acAccept?.Invoke(_acItems[Math.Min(_acIndex, _acItems.Count - 1)]); break;
                case Windows.System.VirtualKey.Down:
                    e.Handled = true; _acIndex = (_acIndex + 1) % _acItems.Count; DrawAutocomplete(); break;
                case Windows.System.VirtualKey.Up:
                    e.Handled = true; _acIndex = (_acIndex - 1 + _acItems.Count) % _acItems.Count; DrawAutocomplete(); break;
                case Windows.System.VirtualKey.Escape:
                    e.Handled = true; HideAutocomplete(); break;
            }
        };
        // Fokus pindah ke luar editor & daftar saran: tutup daftar
        box.LostFocus += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            if (_acPopup is not { IsOpen: true } p) return;
            var focused = box.XamlRoot != null ? Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(box.XamlRoot) as DependencyObject : null;
            for (var d = focused; d != null; d = VisualTreeHelper.GetParent(d))
                if (d == box || d == p.Child) return;
            HideAutocomplete();
        });
        _sqlBox = box;
        var hist = new DropDownButton { Content = Ui.Row(6, Ui.Icon(G.History, 12), Ui.Text(L.T("Riwayat"), 12.5)), IsEnabled = ws.History.Count > 0 };
        var hf = new MenuFlyout();
        foreach (var h in ws.History)
        {
            var sql = h.Sql.Length > 90 ? h.Sql[..90] + "…" : h.Sql;
            var i = new MenuFlyoutItem { Text = h.Db != null ? $"[{h.Db}]  {sql}" : sql };
            i.Click += (_, _) =>
            {
                ws.Query = h.Sql; box.Text = h.Sql;
                if (h.Db != null && ws.UsesSqlTarget) ws.SetSqlTarget(h.Db, true);
            };
            hf.Items.Add(i);
        }
        hist.Flyout = hf;
        var runBtn = Ui.Primary(L.T("Jalankan"), G.Play, () => _ = RunSql(ws));
        ToolTipService.SetToolTip(runBtn, "F5 · Ctrl+Enter");
        runBtn.IsEnabled = !ws.Running && (!ws.UsesSqlTarget || ws.SqlTarget != null);
        _runBtn = runBtn;
        var status = StatusText(ws);
        var multi = ws.Results.Length > 1;
        var bar = multi ? Ui.Columns("*,Auto,Auto,Auto", 8, status, ResultModeSwitch(), hist, runBtn) : Ui.Columns("*,Auto,Auto", 8, status, hist, runBtn);
        UIElement result = ws.Result is { } res ? new ResultGrid(res) : new Border();
        // Beberapa statement: bertumpuk seperti SSMS (bawaan), atau satu tab hasil per statement
        if (multi) result = StackedResults ? StackedResultsView(ws) : Ui.Rows("Auto,*", 8, ResultTabs(ws), result);
        // F5 / Ctrl+Enter berlaku di seluruh area tab SQL (editor, dropdown target, tabel hasil)
        UIElement Scoped(FrameworkElement panel)
        {
            foreach (var a in accelerators) a.ScopeOwner = panel;
            return panel;
        }
        if (!ws.Conn.Engine.IsSql()) return Scoped(Ui.Rows("Auto,Auto,*", 10, box, bar, result));

        // Daftar saran nama tabel tepat di bawah kursor
        _acList = Ui.Col(1);
        _acList.Padding = new Thickness(4);
        _acPopup = new Popup
        {
            IsLightDismissEnabled = false,
            Child = new Border
            {
                Child = _acList, Background = Theme.Card, BorderBrush = Theme.CardStroke, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10), MinWidth = 340, MaxWidth = 520,
            },
        };
        // Popup satu Grid dengan editor, supaya offsetnya dihitung dari pojok kiri atas editor
        var editorHost = new Grid();
        editorHost.Children.Add(box);
        editorHost.Children.Add(_acPopup);
        if (!ws.UsesSqlTarget) return Scoped(Ui.Rows("Auto,Auto,*", 10, editorHost, bar, result));

        // SQL Server / MySQL / MariaDB: target database di atas editor + saran/peringatan
        var target = TargetBar(ws);
        _targetNotes = Ui.Col(6);
        UpdateTargetUi();
        return Scoped(Ui.Rows("Auto,Auto,Auto,Auto,*", 8, target, _targetNotes, editorHost, bar, result));
    }

    // MARK: Hasil bertumpuk (seperti SSMS)

    /// <summary>Hasil yang sedang ditata bertumpuk; lipatan & tinggi grid diingat selama hasilnya sama.</summary>
    private StatementResult[]? _stackFor;
    private readonly HashSet<int> _collapsed = [];
    private readonly Dictionary<int, double> _weights = [];
    private const double MinGridHeight = 120;
    private const double StripHeight = 20;
    /// <summary>Tinggi area hasil bertumpuk terakhir (untuk ukuran awal saat digambar ulang).</summary>
    private double _stackHeight = 420;
    private const double SplitterHeight = 6;

    private static bool StackedResults => Settings.Bool(Settings.DbResultsStacked, true);

    /// <summary>Teks status di samping tombol Jalankan: total baris semua hasil, waktu, jumlah hasil.</summary>
    private static UIElement StatusText(DbWorkspace ws)
    {
        if (ws.Result is not { } r) return Ui.Text(L.T("Tulis query lalu tekan Jalankan"), 12, fg: Theme.Text2);
        if (ws.Results.Length <= 1)
            return Ui.Row(6, Ui.Text(ResultSummary(r), 12.5, FontWeights.Medium), Ui.Text($"· {r.ElapsedMs} ms", 12, fg: Theme.Text2));
        // Beberapa hasil: total baris semua SELECT (SSMS juga menjumlahkan), atau baris terpengaruh bila tidak ada SELECT
        var sets = ws.Results.Where(x => x.Result.Columns.Length > 0).ToList();
        string rows;
        if (sets.Count > 0)
        {
            var total = sets.Sum(x => (long)x.Result.Rows.Length);
            rows = (L10n.English ? total.ToString("N0") + " rows" : L.T("{} baris", total.ToString("N0"))) + (sets.Any(x => x.Result.Truncated) ? " " + L.T("(dipotong)") : "");
        }
        else
        {
            var affected = ws.Results.Sum(x => (long)(x.Result.Affected ?? 0));
            rows = L.T("{} baris terpengaruh", affected);
        }
        var ok = ws.Error == null;
        return Ui.Row(6,
            Ui.Icon(ok ? G.Check : G.Warning, 12, Theme.Brush(ok ? Theme.Green : Theme.Orange)),
            Ui.Text(ok ? L.T("Query berhasil dijalankan") : L.T("Query selesai dengan error"), 12.5, FontWeights.Medium),
            Ui.Text("· " + rows, 12.5, FontWeights.Medium),
            Ui.Text($"· {ws.ScriptMs} ms", 12, fg: Theme.Text2),
            Ui.Text("· " + L.T("{} hasil", ws.Results.Length), 12, fg: Theme.Text2));
    }

    /// <summary>Sakelar kecil "Tampilan hasil: Bertumpuk / Tab" (hanya bila hasil lebih dari satu).</summary>
    private UIElement ResultModeSwitch()
    {
        var stacked = StackedResults;
        Button Chip(string text, bool on, bool value)
        {
            var b = Ui.Plain(Ui.Text(text, 11.5, on ? FontWeights.SemiBold : FontWeights.Normal, on ? Theme.Text : Theme.Text2),
                () => { if (StackedResults == value) return; Settings.Set(Settings.DbResultsStacked, value); RenderWorkspace(); }, new Thickness(8, 3, 8, 3));
            b.Background = on ? Theme.Ink(0.1) : null;
            b.CornerRadius = new CornerRadius(6);
            return b;
        }
        var seg = Ui.Row(2, Chip(L.T("Bertumpuk"), stacked, true), Chip(L.T("Tab"), !stacked, false));
        var box = new Border { Child = seg, Padding = new Thickness(2), CornerRadius = new CornerRadius(8), BorderBrush = Theme.Ink(0.1), BorderThickness = new Thickness(1) };
        return Ui.Row(6, Ui.Text(L.T("Tampilan hasil:"), 11.5, fg: Theme.Text2), box).With(r => r.VerticalAlignment = VerticalAlignment.Center);
    }

    /// <summary>Semua hasil bertumpuk dari atas ke bawah, masing-masing dengan grid sendiri. Tinggi dibagi rata;
    /// pemisah di antara grid bisa diseret (min. 120 px per grid). Kalau tidak muat, area hasil bisa di-scroll.
    /// Grid yang dilipat tidak dibuat sama sekali.</summary>
    private UIElement StackedResultsView(DbWorkspace ws)
    {
        var results = ws.Results;
        if (!ReferenceEquals(_stackFor, results))
        {
            _stackFor = results;
            _collapsed.Clear();
            _weights.Clear();
        }
        var grid = new Grid();
        // Indeks baris grid untuk tiap hasil (null = hasil tanpa kolom / dilipat → tinggi otomatis)
        var gridRows = new RowDefinition?[results.Length];
        var frames = new List<Border>();

        for (var i = 0; i < results.Length; i++)
        {
            var idx = i;
            var sr = results[i];
            var hasRows = sr.Result.Columns.Length > 0;
            var collapsed = _collapsed.Contains(i);

            if (i > 0)
            {
                // Pemisah: bisa diseret bila hasil di atas & di bawahnya sama-sama grid yang terbuka
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(SplitterHeight) });
                var splitter = new RowSplitter();
                splitter.Children.Add(new Border { Height = 2, CornerRadius = new CornerRadius(1), Width = 40, Background = Theme.Ink(0.15), HorizontalAlignment = HorizontalAlignment.Center });
                Grid.SetRow(splitter, grid.RowDefinitions.Count - 1);
                grid.Children.Add(splitter);
                HookSplitter(splitter, grid, gridRows, i);
            }

            // Strip tipis: "Hasil 1 · 1.155 baris", tombol lipat, Ekspor CSV (teks query hanya ada di editor)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var fold = Ui.IconBtn(collapsed ? G.ChevronRight : G.ChevronDown, collapsed ? L.T("Buka hasil ini") : L.T("Lipat hasil ini"), () =>
            {
                if (!_collapsed.Remove(idx)) _collapsed.Add(idx);
                RenderWorkspace();
            }, size: 9);
            fold.Padding = new Thickness(3);
            var export = hasRows ? Ui.IconBtn(G.Export, L.T("Ekspor CSV hasil ini"), () => _ = ExportCsv(sr.Result, ws.SelectedTable?.Name ?? L.T("hasil") + $"-{idx + 1}"), size: 10) : null;
            if (export != null) export.Padding = new Thickness(3);
            var active = idx == ws.ResultIndex && results.Length > 1;
            var strip = Ui.Columns("Auto,Auto,*,Auto", 6, fold,
                Ui.Text(L.T("Hasil {}", idx + 1), 11.5, FontWeights.SemiBold, active ? Theme.AccentBrush : Theme.Text2),
                Ui.Text("· " + ResultSummary(sr.Result), 11, fg: Theme.Text3),
                export);
            strip.Height = StripHeight;
            strip.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(strip, grid.RowDefinitions.Count - 1);
            grid.Children.Add(strip);

            if (collapsed) continue;
            // Grid hasil (pembuat grid yang sama dengan tampilan tunggal)
            var row = hasRows
                ? new RowDefinition { Height = new GridLength(_weights.TryGetValue(i, out var w) ? w : 1, GridUnitType.Star), MinHeight = MinGridHeight }
                : new RowDefinition { Height = GridLength.Auto };
            grid.RowDefinitions.Add(row);
            if (hasRows) gridRows[i] = row;
            var rg = new ResultGrid(sr.Result);
            rg.Activated += () =>
            {
                // Grid yang terakhir diklik = hasil aktif (untuk tombol Ekspor CSV di kanan atas)
                if (ws.ResultIndex == idx) return;
                ws.SetActiveResult(idx);
                foreach (var f in frames) f.BorderBrush = null;
                if (idx < frames.Count && frames[idx] is { } fr) fr.BorderBrush = Theme.AccentBrush;
            };
            var frame = new Border { Child = rg, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11), BorderBrush = active ? Theme.AccentBrush : null };
            while (frames.Count < i) frames.Add(new Border());
            frames.Add(frame);
            Grid.SetRow(frame, grid.RowDefinitions.Count - 1);
            grid.Children.Add(frame);
        }

        // Tinggi minimal semua bagian; kalau lebih tinggi dari area hasil, area hasil di-scroll
        var openGrids = gridRows.Count(r => r != null);
        var autoParts = results.Length * StripHeight + (results.Length - 1) * SplitterHeight
            + results.Where((r, i) => r.Result.Columns.Length == 0 && !_collapsed.Contains(i)).Count() * 70;
        var needed = autoParts + openGrids * MinGridHeight;
        var scroll = new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollMode = ScrollMode.Enabled, HorizontalScrollMode = ScrollMode.Disabled };
        // Tinggi langsung diisi (tinggi area hasil terakhir): tanpa ini pengukuran pertama memberi tinggi tak terbatas
        // dan setiap grid membuat SEMUA barisnya sekaligus (berat untuk hasil ribuan baris)
        grid.Height = Math.Max(_stackHeight, needed);
        scroll.SizeChanged += (s, e) =>
        {
            _stackHeight = e.NewSize.Height;
            grid.Height = Math.Max(e.NewSize.Height, needed);
        };
        // Semua grid dilipat: tumpuk di atas, tidak perlu mengisi tinggi
        if (openGrids == 0) grid.VerticalAlignment = VerticalAlignment.Top;
        return scroll;
    }

    /// <summary>Seret pemisah: ubah tinggi grid terbuka terdekat di atas & di bawahnya (bobot Star = tinggi px saat ini).</summary>
    private void HookSplitter(RowSplitter splitter, Grid grid, RowDefinition?[] gridRows, int below)
    {
        RowDefinition? Above() { for (var k = below - 1; k >= 0; k--) if (gridRows[k] != null) return gridRows[k]; return null; }
        RowDefinition? Below() { for (var k = below; k < gridRows.Length; k++) if (gridRows[k] != null) return gridRows[k]; return null; }
        double startY = 0, hA = 0, hB = 0;
        RowDefinition? a = null, b = null;
        var dragging = false;
        splitter.PointerPressed += (s, e) =>
        {
            a = Above(); b = Below();
            if (a == null || b == null || !e.GetCurrentPoint(splitter).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            dragging = true;
            startY = e.GetCurrentPoint(grid).Position.Y;
            // Bobot semua grid = tinggi sekarang, supaya grid lain tidak ikut berubah saat diseret
            foreach (var r in gridRows) if (r != null) r.Height = new GridLength(Math.Max(1, r.ActualHeight), GridUnitType.Star);
            hA = a.ActualHeight; hB = b.ActualHeight;
            splitter.CapturePointer(e.Pointer);
        };
        splitter.PointerMoved += (s, e) =>
        {
            if (!dragging || a == null || b == null) return;
            e.Handled = true;
            var dy = e.GetCurrentPoint(grid).Position.Y - startY;
            var total = hA + hB;
            var na = Math.Clamp(hA + dy, MinGridHeight, Math.Max(MinGridHeight, total - MinGridHeight));
            a.Height = new GridLength(na, GridUnitType.Star);
            b.Height = new GridLength(Math.Max(MinGridHeight, total - na), GridUnitType.Star);
        };
        void Stop(Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (!dragging) return;
            dragging = false;
            splitter.ReleasePointerCapture(e.Pointer);
            e.Handled = true;
            // Ingat bobot supaya tetap sama setelah tampilan digambar ulang
            for (var k = 0; k < gridRows.Length; k++) if (gridRows[k] is { } r) _weights[k] = r.Height.Value;
        }
        splitter.PointerReleased += (s, e) => Stop(e);
        splitter.PointerCaptureLost += (s, e) => dragging = false;
    }

    private async Task ExportCsv(QueryResult r, string name)
    {
        if (r.Columns.Length == 0) return;
        var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = name };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.Window!.Hwnd);
        picker.FileTypeChoices.Add("CSV", [".csv"]);
        var f = await picker.PickSaveFileAsync();
        if (f == null) return;
        await File.WriteAllTextAsync(f.Path, DbWorkspace.ToCsv(r), new System.Text.UTF8Encoding(true));
        M.Flash(L.T("Disimpan ke {}", f.Name));
    }

    private static string ResultSummary(QueryResult r) =>
        r.Columns.Length == 0
            ? (r.Affected is { } a ? L.T("{} baris terpengaruh", a) : L.T("Selesai"))
            : (L10n.English ? r.Rows.Length.ToString("N0") + " rows" : L.T("{} baris", r.Rows.Length.ToString("N0"))) + (r.Truncated ? " " + L.T("(dipotong)") : "");

    /// <summary>Pilihan hasil per statement: "1 · SELECT d_cc_… · 12 baris", "2 · UPDATE … · 3 baris terpengaruh".</summary>
    private static UIElement ResultTabs(DbWorkspace ws)
    {
        var row = Ui.Row(6);
        for (var i = 0; i < ws.Results.Length; i++)
        {
            var idx = i;
            var sr = ws.Results[i];
            var on = idx == ws.ResultIndex;
            var sql = System.Text.RegularExpressions.Regex.Replace(sr.Sql, @"\s+", " ").Trim();
            var label = sql.Length > 42 ? sql[..42] + "…" : sql;
            var isRows = sr.Result.Columns.Length > 0;
            var chip = Ui.Plain(Ui.Row(6,
                    Ui.Icon(isRows ? G.Table : G.Bolt, 11, on ? Theme.AccentBrush : Theme.Text3),
                    Ui.Text($"{idx + 1}", 12, FontWeights.SemiBold, on ? Theme.Text : Theme.Text2),
                    Ui.Text(label, 12, fg: on ? Theme.Text : Theme.Text2, mono: true).With(t => { t.MaxWidth = 300; t.TextTrimming = TextTrimming.CharacterEllipsis; }),
                    Ui.Text("· " + ResultSummary(sr.Result), 11.5, fg: Theme.Text3)),
                () => ws.ShowResult(idx), new Thickness(10, 5, 10, 5));
            chip.Background = on ? Theme.Ink(0.08) : null;
            chip.BorderBrush = on ? Theme.AccentBrush : Theme.Ink(0.08);
            chip.BorderThickness = new Thickness(1);
            chip.CornerRadius = new CornerRadius(8);
            ToolTipService.SetToolTip(chip, sr.Sql.Length > 600 ? sr.Sql[..600] + "…" : sr.Sql);
            row.Children.Add(chip);
        }
        return new ScrollViewer
        {
            Content = row, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 0, 4)
        };
    }

    /// <summary>Baris "Database": tombol target (daftarnya bisa dicari) + jumlah tabel & cara pakai saran.</summary>
    private UIElement TargetBar(DbWorkspace ws)
    {
        _dbName = Ui.Text(ws.SqlTarget ?? L.T("Pilih database…"), 12.5);
        _dbName.TextTrimming = TextTrimming.CharacterEllipsis;
        var btn = new DropDownButton
        {
            Content = Ui.Row(8, Ui.Icon(G.Database, 13, Theme.AccentBrush), _dbName),
            MinWidth = 200, HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        _dbBtn = btn;

        List<string> All() => ws.TargetDatabases.Count > 0 ? ws.TargetDatabases : ws.Databases;
        var search = Ui.Field(L.T("Cari database…"), width: 280);
        var list = new ListView { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true, MaxHeight = 320, Width = 280 };
        void Fill(string q) => list.ItemsSource = All().Where(d => q.Length == 0 || d.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        search.TextChanged += (_, _) => Fill(search.Text.Trim());
        var mode = Ui.Text("", 11.5, fg: Theme.Text2);
        var flyout = new Flyout { Content = Ui.Col(8, search, mode, list), Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
        // Enter di kotak cari: pilih database pertama yang cocok
        search.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter || list.ItemsSource is not List<string> { Count: > 0 } shown) return;
            e.Handled = true;
            ws.SetSqlTarget(shown[0], true);
            flyout.Hide();
            _sqlBox?.Focus(FocusState.Programmatic);
        };
        list.ItemClick += (_, e) =>
        {
            if (e.ClickedItem is not string db) return;
            ws.SetSqlTarget(db, true);
            flyout.Hide();
            _sqlBox?.Focus(FocusState.Programmatic);
        };
        flyout.Opened += (_, _) =>
        {
            search.Text = ""; Fill("");
            mode.Text = ws.SqlTarget == null ? L.T("Belum ada target")
                : ws.SqlTargetManual ? L.T("Mode: manual — target tidak dipindah otomatis")
                : L.T("Mode: otomatis — target mengikuti tabel di query");
            search.Focus(FocusState.Programmatic);
        };
        btn.Flyout = flyout;

        _catalogRing = new ProgressRing { Width = 14, Height = 14 };
        ToolTipService.SetToolTip(_catalogRing, L.T("Memuat daftar tabel semua database…"));
        _hint = Ui.Text("", 11.5, fg: Theme.Text2);
        _hint.TextTrimming = TextTrimming.CharacterEllipsis;
        _targetMode = Ui.Text("", 11.5, fg: Theme.Text3);
        _autoBtn = Ui.Plain(Ui.Text(L.T("Kembali ke otomatis"), 12, fg: Theme.AccentBrush), ws.ClearManualTarget, new Thickness(4));
        ToolTipService.SetToolTip(_autoBtn, L.T("Target boleh dipindah lagi berdasarkan tabel di query"));
        return Ui.Row(10, Ui.Text("Database", 12.5, FontWeights.SemiBold), btn, _catalogRing, _hint, _targetMode, _autoBtn);
    }

    /// <summary>Perbarui dropdown, status, saran, dan tombol Jalankan sesuai target terbaru.</summary>
    private void UpdateTargetUi()
    {
        if (_ws is not { } ws || !ws.UsesSqlTarget || ws.CurrentTab != DbWorkspace.Tab.Sql || _dbBtn == null || _targetNotes == null) return;
        if (_dbName != null) _dbName.Text = ws.SqlTarget ?? L.T("Pilih database…");
        if (_hint != null)
        {
            var tables = ws.TargetTables().Length;
            _hint.Text = ws.SqlTarget == null ? ""
                : tables > 0 ? L.T("{} tabel · ketik sebagian nama tabel untuk saran (Tab untuk pilih)", tables.ToString("N0", new CultureInfo(L10n.English ? "en-US" : "id-ID")))
                : ws.CatalogLoading ? L.T("memuat daftar tabel…") : "";
        }
        if (_catalogRing != null) { _catalogRing.IsActive = ws.CatalogLoading; _catalogRing.Visibility = ws.CatalogLoading ? Visibility.Visible : Visibility.Collapsed; }
        if (_targetMode != null) _targetMode.Text = ws.SqlTarget == null ? "" : ws.SqlTargetManual ? L.T("dipilih manual") : L.T("otomatis");
        if (_autoBtn != null) _autoBtn.Visibility = ws.SqlTargetManual ? Visibility.Visible : Visibility.Collapsed;
        if (_runBtn != null)
        {
            _runBtn.IsEnabled = !ws.Running && ws.SqlTarget != null;
            ToolTipService.SetToolTip(_runBtn, ws.SqlTarget == null ? L.T("Pilih database target dulu") : "F5 · Ctrl+Enter");
        }

        _targetNotes.Children.Clear();
        InfoBar Note(string msg, InfoBarSeverity sev) => new() { Message = msg, Severity = sev, IsOpen = true, IsClosable = false };
        if (ws.TargetNotice is { } n) _targetNotes.Children.Add(Note(n, InfoBarSeverity.Informational));
        switch (ws.Advice)
        {
            case { Action: SqlTargetAction.Suggest, Database: { } db } a:
            {
                var note = Note(a.IsWrite
                    ? L.T("Tabel {} ada di database {}. Query ini mengubah data, jadi target tidak dipindah otomatis.", a.Table, db)
                    : L.T("Tabel {} tidak ada di {}, tapi ada di {}.", a.Table, ws.SqlTarget ?? "—", db), InfoBarSeverity.Warning);
                note.ActionButton = new Button { Content = L.T("Pakai {}", db) }.With(b => b.Click += (_, _) => ws.SetSqlTarget(db, true));
                _targetNotes.Children.Add(note);
                break;
            }
            case { Action: SqlTargetAction.Choose } a:
            {
                var note = Note(L.T("Tabel {} ada di beberapa database. Pilih target:", a.Table), a.IsWrite ? InfoBarSeverity.Warning : InfoBarSeverity.Informational);
                var choices = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 0, 8) };
                foreach (var c in a.Candidates.Take(8))
                    choices.Children.Add(new Button { Content = c }.With(b => b.Click += (_, _) => ws.SetSqlTarget(c, true)));
                if (a.Candidates.Length > 8) choices.Children.Add(Ui.Text(L.T("+{} lainnya — pilih lewat dropdown", a.Candidates.Length - 8), 11.5, fg: Theme.Text2).With(t => t.VerticalAlignment = VerticalAlignment.Center));
                note.Content = choices;
                _targetNotes.Children.Add(note);
                break;
            }
            case { Action: SqlTargetAction.Explicit, Database: { } db } when !db.Equals(ws.SqlTarget, StringComparison.OrdinalIgnoreCase):
                _targetNotes.Children.Add(Note(L.T("Query menyebut database {} sendiri, jadi yang tertulis di query yang diikuti.", db), InfoBarSeverity.Informational));
                break;
        }
        if (ws.SqlTarget == null) _targetNotes.Children.Add(Note(L.T("Pilih database target sebelum menjalankan query."), InfoBarSeverity.Warning));
        _targetNotes.Visibility = _targetNotes.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Deteksi target dari isi query setelah user berhenti mengetik sebentar.</summary>
    private void RestartAdviceTimer()
    {
        if (_adviceTimer == null)
        {
            _adviceTimer = DispatcherQueue.CreateTimer();
            _adviceTimer.Interval = TimeSpan.FromMilliseconds(450);
            _adviceTimer.IsRepeating = false;
            _adviceTimer.Tick += (_, _) => _ws?.UpdateAdvice();
        }
        _adviceTimer.Stop();
        _adviceTimer.Start();
    }

    /// <summary>Jalankan query tab SQL. SQL Server: deteksi target terbaru, lalu konfirmasi untuk query yang mengubah data.</summary>
    private async Task RunSql(DbWorkspace ws)
    {
        if (ws.Running) return;
        if (ws.UsesSqlTarget)
        {
            _adviceTimer?.Stop();
            ws.UpdateAdvice();
            if (ws.SqlTarget is not { } db) return;
            if (ws.Advice is { IsWrite: true } adv)
            {
                var shown = adv is { Action: SqlTargetAction.Explicit, Database: { } q } && !q.Equals(db, StringComparison.OrdinalIgnoreCase)
                    ? L.T("{} (ditulis di query)", q) : db;
                var ok = await Ui.Confirm(L.T("Jalankan query yang mengubah data?"),
                    L.T("Koneksi: {}\nDatabase: {}\n\nQuery ini bisa mengubah atau menghapus data. Pastikan targetnya benar.", ws.Conn.Title(), shown),
                    L.T("Jalankan"));
                if (!ok) return;
            }
        }
        // Seperti SSMS: ada teks yang diblok → jalankan yang diblok saja; tidak ada → seluruh isi editor.
        // Teks di editor tidak diubah.
        var selected = _sqlBox is { SelectionLength: > 0 } b && b.SelectedText.Trim().Length > 0 ? b.SelectedText : null;
        await ws.Run(selected);
    }

    /// <summary>Tinggi editor mengikuti jumlah baris: minimal 3, maksimal 8 baris (lebih dari itu di-scroll).
    /// Baris panjang yang terlipat ikut dihitung.</summary>
    private void FitEditor(TextBox box)
    {
        var (w, h) = MonoMetrics(box);
        var cols = box.ActualWidth > 40 ? Math.Max(10, (int)((box.ActualWidth - 22) / w)) : int.MaxValue;
        var lines = 0;
        foreach (var line in box.Text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            lines += Math.Max(1, (int)Math.Ceiling(line.Length / (double)cols));
        var target = Math.Clamp(lines, 3, 8) * h + 14;
        if (Math.Abs(box.Height - target) > 0.5 || double.IsNaN(box.Height)) box.Height = target;
    }

    /// <summary>Satu baris saran tabel. <c>Db</c> = database tempat tabel itu (null = database yang sedang dipakai).</summary>
    private sealed record AcItem(string Schema, string Name, bool IsView, ulong? Rows, string? Db, bool ShowDb, string? ColType = null, string? Table = null)
    {
        public bool IsColumn => ColType != null;
    }

    /// <summary>Kata sebelum posisi kolom: setelah kata ini yang diketik biasanya nama kolom.</summary>
    private static readonly string[] ColumnWords =
    [
        "select", "where", "and", "or", "on", "set", "by", "having", "when", "then", "else", "not", "distinct", "top", "case",
        "between", "in", "like", "is", "returning", "output",
    ];

    /// <summary>Teks sebelum kata yang diketik berada di tempat nama kolom? Kata kunci/tanda baca terakhir
    /// (WHERE, AND, ON, SELECT, koma, =, (, …) menentukan; setelah `alias.` selalu ya.</summary>
    private static bool ColumnContext(string before, bool afterDot)
    {
        if (afterDot) return true;
        var i = before.Length;
        while (i > 0 && char.IsWhiteSpace(before[i - 1])) i--;
        if (i == 0) return false;
        var c = before[i - 1];
        if (c is ',' or '(' or '=' or '<' or '>' or '+' or '-' or '*' or '/') return true;
        var end = i;
        while (i > 0 && (char.IsLetterOrDigit(before[i - 1]) || before[i - 1] == '_')) i--;
        var w = before[i..end].ToLowerInvariant();
        return ColumnWords.Contains(w);
    }

    private int _colSeq;

    /// <summary>Schema yang tidak perlu ditulis di depan nama tabel (default engine, atau sama dengan nama database di MySQL).</summary>
    private static bool PlainSchema(AcItem t) => t.Schema is "" or "dbo" or "public" or "main" || (t.Db != null && t.Schema == t.Db);

    /// <summary>Saran nama tabel, tampil sebagai daftar tepat di bawah kursor. SQL Server/MySQL/MariaDB: cari di semua
    /// database yang sudah dimuat (tabel bernama sama di beberapa database muncul per database); engine lain: tabel
    /// database yang sedang dibuka.</summary>
    private static readonly string[] TableWords = ["from", "join", "update", "into", "table", "truncate", "merge", "using", "describe"];
    private static readonly string[] NonTableWords =
    [
        "select", "where", "on", "and", "or", "set", "values", "group", "order", "by", "having", "limit", "top", "case", "when", "then",
        "else", "end", "not", "in", "is", "null", "like", "between", "union", "offset", "output", "returning", "with", "use", "exec",
        "execute", "declare", "if", "begin", "distinct", "count", "sum", "max", "min", "avg", "go",
    ];

    /// <summary>Teks sebelum kata yang diketik berada di tempat nama tabel? Telusuri mundur melewati nama tabel
    /// sebelumnya, alias, dan koma sampai ketemu kata kunci (sama dengan versi Linux).</summary>
    private static bool TableContext(string before)
    {
        var words = 0;
        var i = before.Length;
        while (i > 0)
        {
            while (i > 0 && !(char.IsLetterOrDigit(before[i - 1]) || before[i - 1] is '_' or '[' or ']' or '`' or '"' or '#' or '@' or '$')) i--;
            var end = i;
            while (i > 0 && (char.IsLetterOrDigit(before[i - 1]) || before[i - 1] is '_' or '[' or ']' or '`' or '"' or '#' or '@' or '$')) i--;
            if (end == i) break;
            var raw = before[i..end];
            var quoted = raw[0] is '[' or '`' or '"';
            var w = raw.Trim('[', ']', '`', '"').ToLowerInvariant();
            if (!quoted && TableWords.Contains(w)) return true;
            if (!quoted && NonTableWords.Contains(w)) return false;
            if (++words > 6) return false;
        }
        return false;
    }

    private void UpdateAutocomplete(DbWorkspace ws, TextBox box)
    {
        if (_acPopup == null || _acList == null) return;
        var text = box.Text;
        var caret = Math.Min(box.SelectionStart, text.Length);
        var start = caret;
        while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] is '_' or '#' or '$')) start--;
        var word = text[start..caret];
        // Hanya di tempat nama tabel (setelah FROM, JOIN, UPDATE, INTO, …), supaya Enter tidak dibajak saat mengetik kata kunci/kolom
        var prefix = text[..start];
        if (prefix.EndsWith('.'))
        {
            var p = prefix.Length - 1;
            while (p > 0 && (char.IsLetterOrDigit(prefix[p - 1]) || prefix[p - 1] is '_' or '[' or ']' or '`' or '"')) p--;
            prefix = prefix[..p];
        }
        var dotBefore = start > 0 && text[start - 1] == '.';
        if (!TableContext(prefix) || (dotBefore && word.Length == 0))
        {
            // Bukan tempat nama tabel: saran nama kolom dari tabel di query (setelah WHERE, SELECT, ON, alias., …)
            if (ws.Conn.Engine.IsSql() && ColumnContext(prefix, dotBefore) && (word.Length >= 1 || dotBefore))
                _ = UpdateColumnAutocomplete(ws, box, text, start, caret, word);
            else HideAutocomplete();
            return;
        }
        _colSeq++;
        if (word.Length < 2) { HideAutocomplete(); return; }

        List<AcItem> matches = [];
        if (ws.UsesSqlTarget)
            matches = ws.SearchCatalog(word, 30)
                .Select(h => new AcItem(h.Schema, h.Name, h.IsView, h.Rows, h.Database,
                    h.Duplicated || !h.Database.Equals(ws.SqlTarget, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        // Katalog belum dimuat / engine tanpa katalog lintas database: tabel database yang sedang dibuka (awalan nama)
        if (matches.Count == 0)
            matches = ws.LocalTables().Where(t => t.Name.StartsWith(word, StringComparison.OrdinalIgnoreCase))
                .OrderBy(t => t.Name.Length).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase).Take(10)
                .Select(t => new AcItem(t.Schema, t.Name, t.IsView, t.Rows, null, false))
                .ToList();
        if (matches.Count == 0 || (matches.Count == 1 && matches[0].Name.Equals(word, StringComparison.OrdinalIgnoreCase) && !matches[0].ShowDb))
        {
            HideAutocomplete();
            return;
        }

        // Schema non-default ikut disisipkan, kecuali user sudah menulis "schema."
        var afterDot = start > 0 && text[start - 1] == '.';
        _acItems = matches;
        _acIndex = 0;
        _acAccept = t =>
        {
            var insert = afterDot || PlainSchema(t) ? t.Name : $"{t.Schema}.{t.Name}";
            var current = box.Text;
            // Pakai posisi kata saat daftar dibuat, asal teks sebelumnya tidak berubah
            if (current.Length < caret || current[..start] != text[..start]) current = text;
            var after = caret <= current.Length ? current[caret..] : "";
            var updated = current[..start] + insert + after;
            HideAutocomplete();
            _acInserted = updated;
            box.Text = updated;
            box.SelectionStart = start + insert.Length;
            box.Focus(FocusState.Programmatic);
            // Tabel ada di database lain: pindahkan target ke sana
            if (ws.UsesSqlTarget && t.Db != null && !t.Db.Equals(ws.SqlTarget, StringComparison.OrdinalIgnoreCase))
                ws.SetSqlTarget(t.Db, true, L.T("Target diubah ke {} karena tabel {} ada di sana", t.Db, t.Name));
        };
        DrawAutocomplete();

        PlacePopup(box, text, start);
    }

    /// <summary>Buka daftar saran tepat di bawah kata yang diketik.</summary>
    private void PlacePopup(TextBox box, string text, int start)
    {
        if (_acPopup == null) return;
        // Editor pakai font monospace, jadi posisi kursor bisa dihitung dari jumlah karakter
        var (w, h) = MonoMetrics(box);
        var cols = Math.Max(10, (int)((box.ActualWidth - 18) / w));
        int row = 0, col = 0;
        for (var i = 0; i < start; i++)
        {
            if (text[i] == '\r' || (text[i] == '\n' && (i == 0 || text[i - 1] != '\r'))) { row++; col = 0; }
            else if (++col >= cols) { row++; col = 0; }
        }
        _acPopup.HorizontalOffset = Math.Max(0, Math.Min(col * w + 10, Math.Max(0, box.ActualWidth - 340)));
        _acPopup.VerticalOffset = (row + 1) * h + 12;
        _acPopup.IsOpen = true;
    }

    /// <summary>Saran kolom (dimuat dari server sekali per tabel, lalu dari cache). Hasil yang datang setelah
    /// teks berubah lagi dibuang.</summary>
    private async Task UpdateColumnAutocomplete(DbWorkspace ws, TextBox box, string text, int start, int caret, string word)
    {
        var seq = ++_colSeq;
        // Tunggu sebentar: saat mengetik cepat, hanya kata terakhir yang dicarikan sarannya
        await Task.Delay(120);
        if (seq != _colSeq) return;
        var hits = await ws.SuggestColumns(text, caret, word);
        if (seq != _colSeq || box.Text != text || _acPopup == null || _acList == null) return;
        if (hits.Length == 0 || (hits.Length == 1 && hits[0].Name.Equals(word, StringComparison.OrdinalIgnoreCase)))
        {
            HideAutocomplete();
            return;
        }
        var multiTable = hits.Select(h => h.Table).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1;
        _acItems = hits.Select(h => new AcItem("", h.Name, false, null, multiTable ? (h.Alias ?? h.Table) : null, multiTable, h.DataType, h.Table)).ToList();
        _acIndex = 0;
        _acAccept = t =>
        {
            var current = box.Text;
            if (current.Length < caret || current[..start] != text[..start]) current = text;
            var after = caret <= current.Length ? current[caret..] : "";
            var name = NeedsQuote(t.Name) ? (ws.Conn.Engine == DbEngine.Sqlserver ? $"[{t.Name.Replace("]", "]]")}]" : ws.Conn.Engine is DbEngine.Mysql or DbEngine.Mariadb ? $"`{t.Name}`" : $"\"{t.Name}\"") : t.Name;
            var updated = current[..start] + name + after;
            HideAutocomplete();
            _acInserted = updated;
            box.Text = updated;
            box.SelectionStart = start + name.Length;
            box.Focus(FocusState.Programmatic);
        };
        DrawAutocomplete();
        PlacePopup(box, text, start);
    }

    private static bool NeedsQuote(string n) => n.Length == 0 || !(char.IsLetter(n[0]) || n[0] == '_') || n.Any(c => !(char.IsLetterOrDigit(c) || c == '_'));

    /// <summary>Gambar ulang isi daftar saran (dipakai lagi saat panah atas/bawah menggeser pilihan).</summary>
    private void DrawAutocomplete()
    {
        if (_acList == null) return;
        _acList.Children.Clear();
        for (var i = 0; i < _acItems.Count; i++)
        {
            var t = _acItems[i];
            var sel = i == _acIndex;
            var name = t.IsColumn || PlainSchema(t) ? t.Name : $"{t.Schema}.{t.Name}";
            var mark = new Border { Width = 3, CornerRadius = new CornerRadius(2), Background = sel ? Theme.AccentBrush : null };
            var rows = Ui.Text(t.IsColumn ? t.ColType! : t.Rows?.ToString("N0", new CultureInfo(L10n.English ? "en-US" : "id-ID")) ?? "", 11.5, fg: Theme.Text3, mono: t.IsColumn);
            rows.HorizontalAlignment = HorizontalAlignment.Right;
            // Badge database: tabel dari database lain, atau nama tabel yang ada di beberapa database
            Border? badge = null;
            if (t.ShowDb && t.Db != null)
            {
                badge = Ui.Pill(t.Db, Theme.Text2);
                badge.MaxWidth = 170;
                if (badge.Child is TextBlock bt) { bt.TextTrimming = TextTrimming.CharacterEllipsis; bt.FontWeight = FontWeights.Normal; }
                ToolTipService.SetToolTip(badge, t.Db);
            }
            var line = Ui.Columns("3,Auto,*,Auto,Auto", 8, mark,
                Ui.Icon(t.IsColumn ? "" : t.IsView ? G.Eye : G.Table, 12, sel ? Theme.AccentBrush : Theme.Text3),
                Ui.Text(name, 12.5, fg: Theme.Text, mono: true),
                badge,
                rows);
            var item = Ui.Plain(line, () => _acAccept?.Invoke(t), new Thickness(8, 5, 10, 5));
            item.HorizontalAlignment = HorizontalAlignment.Stretch;
            if (sel) item.Background = Theme.Ink(0.08);
            _acList.Children.Add(item);
        }
    }

    private void HideAutocomplete()
    {
        if (_acPopup != null) _acPopup.IsOpen = false;
        _acItems = [];
        _acAccept = null;
    }

    /// <summary>Lebar & tinggi satu karakter di editor, diukur sekali.</summary>
    private (double W, double H) MonoMetrics(TextBox box)
    {
        if (_mono.W > 0) return _mono;
        var probe = new TextBlock { Text = new string('0', 10), FontFamily = Theme.MonoFont, FontSize = box.FontSize };
        probe.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        var w = probe.DesiredSize.Width / 10;
        _mono = (w > 1 ? w : box.FontSize * 0.6, Math.Max(probe.DesiredSize.Height, box.FontSize * 1.35));
        return _mono;
    }

    private UIElement ServerOverview(DbWorkspace ws)
    {
        var head = Ui.Col(3, Ui.Text(L.T("Pilih database"), 18, FontWeights.Bold), Ui.Secondary(L.T("{} database pengguna · {} database sistem", ws.UserDatabases.Count, ws.SystemDbs.Count)));
        var rep = new ItemsRepeater
        {
            Layout = new UniformGridLayout { MinItemWidth = 200, MinItemHeight = 64, MinColumnSpacing = 10, MinRowSpacing = 10, ItemsStretch = UniformGridLayoutItemsStretch.Fill },
            ItemsSource = ws.UserDatabases.Concat(ws.ShowSystem ? ws.SystemDbs : []).Select((db, i) =>
            {
                var n = ws.DbTables.TryGetValue(db, out var t) ? L.T("{} tabel", t.Length) : "";
                var b = Ui.Plain(Ui.Columns("Auto,*", 10, Ui.TintIcon(G.Database, "#F97316", 32, 13, 9), Ui.Col(1, Ui.Text(db, 13, FontWeights.SemiBold), Ui.Text(n, 11, fg: Theme.Text2))),
                    () => _ = ws.SelectDatabase(db), new Thickness(12));
                b.Background = Theme.Card; b.BorderBrush = Theme.CardStroke; b.BorderThickness = new Thickness(1); b.CornerRadius = new CornerRadius(12);
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                Ui.StaggerIn(b, i);
                return (object)b;
            }).ToList()
        };
        return new ScrollViewer { Content = Ui.Col(16, head, rep) };
    }

    private UIElement DbOverview(DbWorkspace ws)
    {
        var db = ws.SelectedDb!;
        var tables = ws.DbTables.TryGetValue(db, out var t) ? t : null;
        if (tables == null) return Loading(ws);
        var totalRows = tables.Sum(x => (decimal)(x.Rows ?? 0));
        var totalSize = tables.Aggregate(0UL, (a, x) => a + (x.SizeBytes ?? 0));
        var id = new CultureInfo(L10n.English ? "en-US" : "id-ID");
        UIElement Stat(string label, string value, string glyph) => Ui.Card(Ui.Row(10, Ui.Icon(glyph, 16, Theme.AccentBrush), Ui.Col(1, Ui.Text(value, 16, FontWeights.Bold), Ui.Text(label, 11, fg: Theme.Text2))), 12, 12);
        var stats = Ui.Row(10, Stat(L.T("Tabel"), tables.Count(x => !x.IsView).ToString(), G.Table), Stat("View", tables.Count(x => x.IsView).ToString(), G.Eye),
            Stat(L.T("Perkiraan baris"), totalRows.ToString("N0", id), G.List), Stat(L.T("Ukuran"), totalSize > 0 ? Ui.Bytes(totalSize) : "—", G.Database));
        var filter = new TextBox { PlaceholderText = L.T("Filter tabel"), Text = _overviewFilter, Width = 220 };
        var listHost = new Border();
        void RenderRows()
        {
            var f = _overviewFilter.Trim();
            var shown = tables.Where(x => f.Length == 0 || x.Name.Contains(f, StringComparison.OrdinalIgnoreCase)).ToList();
            var header = Ui.Columns("*,80,110,100", 10, Ui.Caps(L.T("Tabel")), Ui.Caps(L.T("Tipe")), Ui.Caps(L.T("Baris")).With(x => x.HorizontalAlignment = HorizontalAlignment.Right), Ui.Caps(L.T("Ukuran")).With(x => x.HorizontalAlignment = HorizontalAlignment.Right));
            header.Padding = new Thickness(12, 0, 12, 4);
            var rows = new ItemsRepeater
            {
                ItemsSource = Enumerable.Range(0, shown.Count).ToList(),
                ItemTemplate = new RowFactory(i =>
                {
                    var x = shown[i];
                    var row = Ui.Columns("*,80,110,100", 10,
                        Ui.Row(8, Ui.Icon(x.IsView ? G.Eye : G.Table, 12, Theme.Text2), Ui.Text(x.Name, 12.5, FontWeights.Medium)),
                        Ui.Text(x.IsView ? "View" : L.T("Tabel"), 11.5, fg: Theme.Text2),
                        Ui.Text(x.RowsText() ?? "—", 11.5, fg: Theme.Text2, mono: true).With(y => y.HorizontalAlignment = HorizontalAlignment.Right),
                        Ui.Text(x.SizeText() ?? "—", 11.5, fg: Theme.Text2, mono: true).With(y => y.HorizontalAlignment = HorizontalAlignment.Right));
                    var b = Ui.Plain(row, () => _ = ws.OpenTable(x, db), new Thickness(12, 7, 12, 7));
                    b.HorizontalAlignment = HorizontalAlignment.Stretch;
                    ToolTipService.SetToolTip(b, L.T("Telusuri →"));
                    return b;
                })
            };
            listHost.Child = shown.Count == 0
                ? Ui.Secondary(tables.Length == 0 ? L.T("Database ini belum punya tabel") : L.T("Tidak ada tabel yang cocok")).With(x => { x.HorizontalAlignment = HorizontalAlignment.Center; x.Margin = new Thickness(0, 40, 0, 0); })
                : Ui.Rows("Auto,*", 0, header, new ScrollViewer { Content = rows });
        }
        filter.TextChanged += (_, _) => { _overviewFilter = filter.Text; RenderRows(); };
        RenderRows();
        var card = Ui.Card(Ui.Rows("Auto,*", 10, Ui.Columns("*,Auto", 8, Ui.Text(db, 15, FontWeights.SemiBold), filter), listHost), 12, 12);
        return Ui.Rows("Auto,*", 12, stats, card);
    }

    private async Task ExportCsv(DbWorkspace ws)
    {
        if (ws.ShownResult is not { } r || r.Columns.Length == 0) return;
        await ExportCsv(r, ws.SelectedTable?.Name ?? L.T("hasil"));
    }
}

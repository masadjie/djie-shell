using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using uniffi.djie_core;

namespace DjieShell;

internal enum Phase { Welcome, CreatePassword, Restore, Locked, Main }

internal enum Section { Dashboard, Hosts, ServerAdmin, Team, Keychain, Forwarding, Sftp, Database, LocalServer, Docker, Snippets, KnownHosts, Logs, Donate, About, Account, Settings }

internal enum SyncKind { Off, Idle, Syncing, Synced, Failed, NeedsLogin }

internal static class SectionInfo
{
    /// <summary>Menu sidebar per kategori (judul lewat L.T).</summary>
    public static readonly (string Id, string Title, Section[] Items)[] Groups =
    [
        ("main", "Utama", new[] { Section.Dashboard, Section.Hosts }),
        ("server", "Server", new[] { Section.ServerAdmin, Section.Docker, Section.LocalServer }),
        ("data", "File & Data", new[] { Section.Sftp, Section.Database }),
        ("access", "Akses & Jaringan", new[] { Section.Keychain, Section.KnownHosts, Section.Forwarding, Section.Team }),
        ("tools", "Alat", new[] { Section.Snippets, Section.Logs, Section.Settings }),
    ];
    public static readonly Section[] Main = Groups.SelectMany(g => g.Items).ToArray();
    public static readonly Section[] Community = [Section.Donate, Section.About];

    public static string Title(this Section s) => L.T(s switch
    {
        Section.Dashboard => "Dashboard", Section.Hosts => "Hosts", Section.ServerAdmin => "Kelola Server", Section.Team => "Tim", Section.Keychain => "Keychain", Section.Forwarding => "Port Forwarding", Section.Sftp => "SFTP",
        Section.Database => "Database", Section.LocalServer => "Server Lokal", Section.Docker => "Docker", Section.Snippets => "Snippets", Section.KnownHosts => "Known Hosts", Section.Logs => "Logs",
        Section.Donate => "Donasi", Section.About => "Tentang", Section.Settings => "Pengaturan", _ => "Akun",
    });

    public static string Glyph(this Section s) => s switch
    {
        Section.Dashboard => G.Gauge, Section.Hosts => G.Server, Section.ServerAdmin => G.Wrench, Section.Team => G.People, Section.Keychain => G.Key, Section.Forwarding => G.Forward, Section.Sftp => G.Folder,
        Section.Database => G.Database, Section.LocalServer => G.Stack, Section.Docker => G.Apps, Section.Snippets => G.Code, Section.KnownHosts => G.Fingerprint, Section.Logs => G.History,
        Section.Donate => G.Heart, Section.About => G.Info, Section.Settings => G.Settings, _ => G.Person,
    };

    public static string Tint(this Section s) => s switch
    {
        Section.Dashboard => "#F43F5E", Section.Hosts => "#3B82F6", Section.ServerAdmin => "#0EA5E9", Section.Team => "#22C55E", Section.Keychain => "#F59E0B", Section.Forwarding => "#10B981", Section.Sftp => "#06B6D4",
        Section.Database => "#F97316", Section.LocalServer => "#EAB308", Section.Docker => "#2496ED", Section.Snippets => "#8B5CF6", Section.KnownHosts => "#EC4899", Section.Logs => "#64748B",
        Section.Donate => "#EF4444", Section.About => "#6366F1", Section.Settings => "#71717A", _ => "#14B8A6",
    };
}

/// <summary>State utama app. Semua data persisten lewat Vault (djie-core, Rust) — sama dengan AppModel.swift.</summary>
internal sealed class AppModel
{
    public Phase Phase { get; private set; }
    public Section Section { get; private set; } = Section.Hosts;
    public Host[] Hosts { get; private set; } = [];
    /// <summary>Nama grup host pribadi yang dipakai, urut abjad (tanpa grup host tim).</summary>
    public string[] Groups { get; private set; } = [];
    public SshKey[] Keys { get; private set; } = [];
    /// <summary>Identitas login (username + password / key) yang bisa dipakai banyak host.</summary>
    public Credential[] Credentials { get; private set; } = [];
    public Snippet[] Snippets { get; private set; } = [];
    public PortForward[] Forwards { get; private set; } = [];
    public SessionLog[] Logs { get; private set; } = [];
    public DbConnection[] Databases { get; private set; } = [];
    /// <summary>Tim yang dimiliki / diikuti, key milik host tim (terpisah dari Keychain), dan undangan yang belum diterima.</summary>
    public TeamInfo[] Teams { get; private set; } = [];
    public SshKey[] TeamKeys { get; private set; } = [];
    public TeamInvite[] TeamInvites { get; private set; } = [];
    public bool TeamBusy { get; private set; }
    public string? TeamError { get; set; }
    private DispatcherQueueTimer? _teamTimer;
    /// <summary>Koneksi database yang sedang dibuka (tab database aktif).</summary>
    public DbWorkspace? DbWorkspace { get; private set; }
    /// <summary>Semua koneksi database yang terbuka, tampil sebagai tab di bar tab (seperti tab SSH).</summary>
    public List<DbWorkspace> DbTabs { get; } = [];
    /// <summary>Tab database yang sedang tampil di layar (bukan terminal, bukan halaman lain).</summary>
    public bool DbTabActive(DbWorkspace ws) => HomeShown && Section == Section.Database && DbWorkspace == ws;

    public string? AccountEmail { get; private set; }
    public string? PendingAccountEmail { get; set; }
    public byte[]? PendingRemoteBlob { get; set; }
    public string? ProfileName { get; private set; } = Settings.Str(Settings.ProfileName);

    public List<TerminalSession> Sessions { get; } = [];
    private Guid? _activeSessionId;
    /// <summary>Sesi yang tampil / fokus. Di workspace = sesi panel yang fokus (null bila panel itu kosong).
    /// Memilih sesi di luar workspace yang tampil otomatis meninggalkan workspace itu.</summary>
    public Guid? ActiveSessionId
    {
        get => _activeSessionId;
        private set
        {
            _activeSessionId = value;
            if (ActiveWorkspaceId != null && (value is not { } id || ActiveWorkspace?.Contains(id) != true)) ActiveWorkspaceId = null;
        }
    }

    /// <summary>Panel Info server (spesifikasi & grafik) untuk host di tab aktif.</summary>
    public bool ShowServerInfo { get; private set; }
    public ServerStats? ServerStats { get; private set; }

    public void ToggleServerInfo(bool? show = null)
    {
        ShowServerInfo = show ?? !ShowServerInfo;
        SyncServerStats();
        Raise("serverinfo");
    }

    /// <summary>Hubungkan / putus panel Info server mengikuti tab aktif.</summary>
    public void SyncServerStats()
    {
        var s = ActiveSession;
        if (!ShowServerInfo || s == null || s.IsLocal || SshTarget(s.Host.Id) is not { } target)
        {
            if (ServerStats == null) return;
            ServerStats.Stop();
            ServerStats = null;
            Raise("serverinfo");
            return;
        }
        if (ServerStats?.Host.Id == s.Host.Id) return;
        ServerStats?.Stop();
        ServerStats = new ServerStats(s.Host);
        ServerStats.Start(target);
        Raise("serverinfo");
    }

    public void RetryServerStats()
    {
        if (ServerStats is { } st && SshTarget(st.Host.Id) is { } t) st.Retry(t);
    }
    public HashSet<string> Selection { get; } = [];
    public string? Toast { get; private set; }
    public Host? EditingHost { get; private set; }

    public SyncKind Sync { get; private set; } = SyncKind.Off;
    public DateTimeOffset? LastSynced { get; private set; }
    public string? SyncError { get; private set; }
    public AvailableUpdate? Update { get; private set; }
    public bool UpdateDismissed { get; set; }
    /// <summary>Progres unduhan update (0–1) saat "Update sekarang" berjalan; null bila tidak sedang mengunduh.</summary>
    public double? UpdateProgress { get; private set; }

    /// <summary>Unduh & pasang update (issue #1: update otomatis). App ditutup oleh installer lalu dibuka lagi.</summary>
    public async Task InstallUpdate()
    {
        if (Update is not { } u || UpdateProgress != null) return;
        if (u.Download == null) { Ui.Open(u.Page); return; }
        if (Sessions.Any(s => s.State == TerminalSession.Status.Connected) &&
            !await Ui.Confirm(L.T("Update Djie Shell {}?", u.Version), L.T("Djie Shell akan ditutup sebentar untuk memasang versi baru, lalu dibuka lagi. Sesi terminal yang terbuka akan terputus."), L.T("Update sekarang"), false))
            return;
        UpdateProgress = 0; Raise("update");
        try
        {
            var progress = new Progress<double>(p => { UpdateProgress = p; Raise("update"); });
            await UpdateChecker.Install(u, progress, CancellationToken.None);
            Microsoft.UI.Xaml.Application.Current.Exit();
        }
        catch (Exception e)
        {
            UpdateProgress = null; Raise("update");
            Flash(L.T("Update gagal: {}", Errors.Text(e)));
        }
    }

    public TunnelManager Tunnels { get; } = new();
    public SftpModel Sftp { get; }
    public StackModel Stack { get; }
    public DockerModel Docker { get; }
    public DashboardModel Dashboard { get; }
    public AdminModel Admin { get; }
    public BackupModel Backups { get; }

    public bool IsDark { get; private set; } = true;
    public string Appearance { get; private set; } = Settings.Str(Settings.Appearance) ?? "dark";

    /// <summary>Kategori perubahan: phase, data, nav, sessions, toast, sync, update, editing, selection, theme, db, sftp, tunnels.</summary>
    public event Action<string>? Changed;

    private Vault? _vault;
    private CancellationTokenSource? _syncCts;
    private DriveClient.RemoteFile? _remoteFile;
    private readonly DispatcherQueue _dq;
    private readonly Windows.UI.ViewManagement.UISettings _ui = new();

    public AppModel()
    {
        _dq = DispatcherQueue.GetForCurrentThread();
        Phase = DjieCoreMethods.VaultExists(Config.VaultPath) ? Phase.Locked : Phase.Welcome;
        Sftp = new SftpModel(this);
        Stack = new StackModel(this);
        Docker = new DockerModel(this);
        Dashboard = new DashboardModel(this);
        Admin = new AdminModel(this);
        Backups = new BackupModel(this);
        Tunnels.Changed += () => Raise("tunnels");
        // Buka otomatis (issue: buka vault tiap kali bikin repot): kunci dari Credential Manager
        if (Phase == Phase.Locked && AutoLock.Read() is { } key)
            _dq.TryEnqueue(async () =>
            {
                try { var path = Config.VaultPath; Open(await Task.Run(() => Vault.UnlockWithKey(path, key))); }
                catch { /* gagal: layar kunci biasa tetap tampil */ }
            });
        IsDark = ComputeDark();
        _ui.ColorValuesChanged += (_, _) => _dq.TryEnqueue(() =>
        {
            var d = ComputeDark();
            if (d != IsDark) { IsDark = d; Raise("theme"); }
        });
    }

    public void Raise(string what)
    {
        // Susunan sesi / broadcast berubah → perbarui panel mana yang menahan Enter untuk diperiksa
        if (what == "sessions") SyncBroadcastGuard();
        Changed?.Invoke(what);
    }

    // MARK: Tampilan

    private bool ComputeDark()
    {
        if (Appearance == "light") return false;
        if (Appearance == "dark") return true;
        var bg = _ui.GetColorValue(Windows.UI.ViewManagement.UIColorType.Background);
        return bg.R < 128;
    }

    /// <summary>Ganti gaya tema (Tenang / Aurora) dan gambar ulang seluruh tampilan.</summary>
    public void SetThemeStyle(string style)
    {
        Settings.Set(Theme.StyleKey, style);
        Raise("theme");
    }

    /// <summary>Tema bawaan / ukuran font terminal diubah di Pengaturan: terapkan ke semua tab.</summary>
    public void ApplyTerminalLook()
    {
        foreach (var s in Sessions) { if (s.ThemeId == null) s.PushTheme(); s.PushConfig(); }
    }

    public void SetAppearance(string mode)
    {
        Appearance = mode;
        Settings.Set(Settings.Appearance, mode);
        IsDark = ComputeDark();
        foreach (var s in Sessions) if (s.ThemeId == null) s.PushTheme();
        Raise("theme");
    }

    public bool HideAddresses
    {
        get => Settings.Bool(Settings.HideAddresses, true);
        set { Settings.Set(Settings.HideAddresses, value); Raise("data"); }
    }

#if DEBUG
    /// <summary>Vault contoh untuk tes tampilan (hanya build debug, folder DJIE_DATA_DIR).</summary>
    public void LoadDemo()
    {
        var path = Config.VaultPath;
        var v = File.Exists(path) ? Vault.Unlock(path, "demo-password-123") : Vault.Create(path, "demo-password-123");
        if (v.Hosts().Length == 0)
        {
            var samples = new[] {
                ("prod-api", "10.0.1.10", "Production", new[] { "api", "prod" }, "#3FD0B4", "ubuntu"),
                ("prod-db", "10.0.1.20", "Production", new[] { "postgres" }, "#F0616D", "postgres"),
                ("staging", "staging.djie.local", "Staging", new[] { "web" }, "#5B9CF5", "deploy"),
                ("homelab", "192.168.1.5", (string?)null, new[] { "pi" }, "#9D7CF2", "pi"),
            };
            foreach (var (label, hostname, group, tags, color, user) in samples)
                v.UpsertHost(HostExt.Blank() with { Label = label, Hostname = hostname, Group = group, Tags = tags, Color = color, Username = user });
            v.GenerateKey("Laptop Windows");
            var hs = v.Hosts();
            v.UpsertSnippet(new Snippet("", "Cek disk", "df -h", 0, false));
            v.UpsertSnippet(new Snippet("", "Update sistem", "sudo apt update && sudo apt upgrade -y", 0, false));
            v.UpsertForward(new PortForward("", "Postgres prod", hs[1].Id, ForwardKind.Local, "127.0.0.1", 5433, "localhost", 5432, 0, false));
            var l = v.StartLog(hs[0].Id, hs[0].Title(), hs[0].Address());
            v.FinishLog(l, 0);
            v.UpsertDatabase(new DbConnection("", "Produksi API", DbEngine.Postgres, "10.0.1.20", 5432, "postgres", null, "app", "", true, hs[0].Id, "#336791", 0, false));
            v.UpsertDatabase(new DbConnection("", "Cache", DbEngine.Redis, "127.0.0.1", 6379, "", null, "0", "", false, null, "#DC382D", 0, false));
        }
        var env = Environment.GetEnvironmentVariable("DJIE_TEST_HOST");
        if (env is { Length: > 0 })
        {
            // DJIE_TEST_HOST=user@host:port ; DJIE_TEST_PW=password ; DJIE_TEST_KEY=path private key
            var at = env.IndexOf('@'); var colon = env.LastIndexOf(':');
            var h = HostExt.Blank() with
            {
                Label = "server-tes", Username = env[..at], Hostname = env[(at + 1)..colon], Port = ushort.Parse(env[(colon + 1)..]), Color = "#F2A65A",
                Password = Environment.GetEnvironmentVariable("DJIE_TEST_PW"),
            };
            if (Environment.GetEnvironmentVariable("DJIE_TEST_KEY") is { Length: > 0 } kp)
            {
                var pem = File.ReadAllText(kp);
                var k = v.Keys().FirstOrDefault(x => x.Label == "tes-terminal" && x.PrivateKey.Trim() == pem.Trim())
                        ?? v.ImportKey("tes-terminal", pem, Environment.GetEnvironmentVariable("DJIE_TEST_KEYPASS"));
                h = h with { Auth = AuthMethod.Key, KeyId = k.Id };
            }
            // DJIE_TEST_PROXY=socks5|http,host,port,user,pass
            if (Environment.GetEnvironmentVariable("DJIE_TEST_PROXY") is { Length: > 0 } px && px.Split(',') is { Length: 5 } pp)
                h = h with { Proxy = new HostProxy(pp[0] == "http" ? ProxyKind.Http : ProxyKind.Socks5, pp[1], ushort.Parse(pp[2]), pp[3], pp[4]) };
            var old = v.Hosts().FirstOrDefault(x => x.Label == "server-tes");
            v.UpsertHost(old == null ? h : h with { Id = old.Id });
        }
        // DJIE_DASH_HOSTS="label|host|port|user|grup|#warna;..." (key DJIE_TEST_KEY) menggantikan semua host contoh
        if (Environment.GetEnvironmentVariable("DJIE_DASH_HOSTS") is { Length: > 0 } dash && Environment.GetEnvironmentVariable("DJIE_TEST_KEY") is { Length: > 0 } dkp)
        {
            var pem = File.ReadAllText(dkp);
            var k = v.Keys().FirstOrDefault(x => x.Label == "tes-dashboard" && x.PrivateKey.Trim() == pem.Trim()) ?? v.ImportKey("tes-dashboard", pem, null);
            foreach (var old in v.Hosts()) v.DeleteHost(old.Id);
            foreach (var item in dash.Split(';'))
            {
                var f = item.Split('|');
                if (f.Length != 6 || !ushort.TryParse(f[2], out var port)) continue;
                v.UpsertHost(HostExt.Blank() with { Label = f[0], Hostname = f[1], Port = port, Username = f[3], Group = f[4].Length == 0 ? null : f[4], Color = f[5], Auth = AuthMethod.Key, KeyId = k.Id });
            }
        }
        Open(v);
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_SECTION") is { Length: > 0 } sec && Enum.TryParse<Section>(sec, true, out var s)) Navigate(s);
        // Tes Tim dengan Drive tiruan: DJIE_DRIVE_BASE + DJIE_TEST_DRIVE_TOKEN/EMAIL; DJIE_DEMO_TEAM=admin|member
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_TEAM") is { Length: > 0 } role) _ = DemoTeam(role);
        // DJIE_DEMO_STACK=web,postgres : nyalakan layanan Server Lokal; DJIE_DEMO_STACK_INSTALL=nginx,php : unduh dulu
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_STACK") is { } stackList) _ = DemoStack(stackList);
        // DJIE_DEMO_DOCKER=<id host> | local : buka halaman Docker
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_DOCKER") is { Length: > 0 } dk) _ = DemoDocker(dk);
        // DJIE_DEMO_SPLIT=3 : split terminal lokal; DJIE_DEMO_BROADCAST=1; DJIE_DEMO_SPLIT_TYPE = teks diketik di panel aktif
        if (int.TryParse(Environment.GetEnvironmentVariable("DJIE_DEMO_SPLIT"), out var n) && n > 1) _ = DemoSplit(n);
        // DJIE_DEMO_BACKUP_DB="label|engine|port|user|pw|db|host ssh" : koneksi tes + dialog Backup; DJIE_DEMO_BACKUP_RUN=1
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_BACKUP_DB") is { Length: > 0 } bspec && bspec.Split('|') is { Length: 7 } bf)
        {
            var engine = bf[1] == "postgres" ? DbEngine.Postgres : bf[1] == "mariadb" ? DbEngine.Mariadb : DbEngine.Mysql;
            var ssh = Hosts.FirstOrDefault(h => h.Title() == bf[6])?.Id;
            var saved = _vault!.UpsertDatabase(new DbConnection("", bf[0], engine, "127.0.0.1", ushort.Parse(bf[2]), bf[3], bf[4], bf[5], "", false, ssh, "#C0765A", 0, false));
            DataChanged();
            Navigate(Section.Database);
            _ = DemoBackup(saved);
        }
        // DJIE_DEMO_ADMIN=judul host, DJIE_DEMO_ADMIN_TAB=Processes|Services|Cron|Logs, DJIE_DEMO_ADMIN_SERVICE=nama
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_ADMIN") is { Length: > 0 } adm) _ = DemoAdmin(adm);
        // DJIE_DEMO_DASHBOARD_SELECT=judul1,judul2 : pilih server; DJIE_DEMO_DASHBOARD_SPLIT = teks diketik setelah Split & broadcast
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_DASHBOARD_SELECT") is { Length: > 0 } dsel) _ = DemoDashboard(dsel);
        var test = Hosts.FirstOrDefault(x => x.Label == "server-tes");
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_LIGHT") == "1") SetAppearance("light");
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_EDIT") is "1" or "test") Edit(Environment.GetEnvironmentVariable("DJIE_DEMO_EDIT") == "test" ? test : Hosts.FirstOrDefault());
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_SFTP") == "1" && test != null) _ = DemoSftp(test);
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_TUNNEL") is { Length: > 0 } tport && test != null)
        {
            // Tunnel tes: 127.0.0.1:<tport> → 127.0.0.1:<port ssh server> lewat server-tes
            var f = Forwards.FirstOrDefault(x => x.Label == "tunnel-tes") ?? _vault!.UpsertForward(new PortForward("", "tunnel-tes", test.Id, ForwardKind.Local, "127.0.0.1", ushort.Parse(tport), "127.0.0.1", test.Port, 0, false));
            Reload();
            Navigate(Section.Forwarding);
            ToggleTunnel(f);
        }
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_DB") == "1")
        {
            if (Environment.GetEnvironmentVariable("DJIE_DEMO_DBTREE") is "0" or "1") Settings.Set(Settings.DbShowTree, Environment.GetEnvironmentVariable("DJIE_DEMO_DBTREE") == "1");
            var file = Path.Combine(Config.DataDir, "toko.sqlite");
            var conn = Databases.FirstOrDefault(x => x.Label == "Toko Lokal") ?? _vault!.UpsertDatabase(new DbConnection("", "Toko Lokal", DbEngine.Sqlite, "", 0, "", null, "", file, false, null, "#0F80CC", 0, false));
            Reload();
            _ = Task.Run(async () =>
            {
                if (!File.Exists(file))
                {
                    var s = await DbSession.Connect(conn, null);
                    await s.Run("CREATE TABLE produk (id INTEGER PRIMARY KEY, nama TEXT, harga INTEGER, stok INTEGER, kategori TEXT)");
                    await s.Run("CREATE TABLE pelanggan (id INTEGER PRIMARY KEY, nama TEXT, kota TEXT)");
                    await s.Run("CREATE VIEW stok_rendah AS SELECT * FROM produk WHERE stok < 10");
                    await s.Run("INSERT INTO produk (nama, harga, stok, kategori) VALUES ('Kopi Gayo 250g', 85000, 42, 'Minuman'), ('Teh Tarik', 18000, 7, 'Minuman'), ('Keripik Pisang', 22000, 120, 'Camilan'), ('Kue Adee', 35000, NULL, 'Kue'), ('Madu Hutan', 120000, 5, 'Herbal'), ('Kopi Ulee Kareng', 65000, 31, 'Minuman')");
                }
            }).ContinueWith(_ => _dq.TryEnqueue(async () =>
            {
                await OpenDatabase(conn);
                var mode = Environment.GetEnvironmentVariable("DJIE_DEMO_DBTAB");
                if (DbWorkspace is { } ws && ws.DbTables.TryGetValue("main", out var tables) && tables.FirstOrDefault(x => x.Name == "produk") is { } t && mode != "overview")
                {
                    if (mode == "sql") { ws.CurrentTab = DbWorkspace.Tab.Sql; ws.Query = "SELECT nama, harga, stok, kategori FROM produk ORDER BY harga DESC;"; await ws.OpenTable(t, "main"); await ws.SetTab(DbWorkspace.Tab.Sql); await ws.Run(); }
                    else if (mode == "structure") { await ws.OpenTable(t, "main"); await ws.SetTab(DbWorkspace.Tab.Structure); }
                    else if (mode == "search")
                    {
                        // DJIE_DEMO_DBFIND=kolom=nilai;kolom=nilai ; DJIE_DEMO_DBSUBMIT=1 ; DJIE_DEMO_DBQUICK=teks
                        await ws.OpenTable(t, "main"); await ws.SetTab(DbWorkspace.Tab.Search);
                        foreach (var pair in (Environment.GetEnvironmentVariable("DJIE_DEMO_DBFIND") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
                            if (pair.Split('=', 2) is [var k, var v] && ws.SearchForm.FirstOrDefault(x => x.Column == k) is { } fld) fld.Value = v;
                        await ws.SetTab(DbWorkspace.Tab.Search);
                        if (Environment.GetEnvironmentVariable("DJIE_DEMO_DBSUBMIT") == "1") await ws.SubmitSearch();
                        if (Environment.GetEnvironmentVariable("DJIE_DEMO_DBQUICK") is { Length: > 0 } q) { ws.QuickSearch = q; await ws.SubmitQuickSearch(); }
                    }
                    else await ws.OpenTable(t, "main");
                }
            }));
        }
        // DJIE_DEMO_LOCAL=powershell|cmd|wsl|pwsh : buka terminal lokal (DJIE_DEMO_RUN dikirim setelah siap)
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_LOCAL") is { Length: > 0 } ls)
            OpenLocalTerminal(LocalShell.Available.FirstOrDefault(x => x.Id == ls), Environment.GetEnvironmentVariable("DJIE_DEMO_RUN"));
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_CONNECT") == "1" && Hosts.FirstOrDefault(x => x.Label == "server-tes") is { } t)
        {
            Connect([t.Id], Environment.GetEnvironmentVariable("DJIE_DEMO_RUN"));
            if (Environment.GetEnvironmentVariable("DJIE_DEMO_INFO") == "1") ToggleServerInfo(true);
            // DJIE_DEMO_TYPE = ketikan dipisah "|" (\r = Enter, <accept> = terima saran autocomplete)
            var steps = (Environment.GetEnvironmentVariable("DJIE_DEMO_TYPE") ?? "").Split('|').Select(x => x.Replace("\\r", "\r")).ToList();
            for (int i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                if (step.Length == 0) continue;
                _ = Task.Delay(4000 + i * 1300).ContinueWith(_ => _dq.TryEnqueue(() =>
                {
                    if (step == "<accept>") ActiveSession?.DebugAccept(); else ActiveSession?.Send(step);
                }));
            }
        }
    }
#endif

    // MARK: Vault

    public void SetPhase(Phase p) { Phase = p; Raise("phase"); }

    public async Task CreateVault(string password)
    {
        var path = Config.VaultPath;
        var v = await Task.Run(() => Vault.Create(path, password));
        if (PendingAccountEmail != null) v.SetAccountEmail(PendingAccountEmail);
        Open(v);
        if (HelloUnlock.HasStoredKey) HelloUnlock.Store(v.ExportKey());
    }

    public async Task Unlock(string password)
    {
        var path = Config.VaultPath;
        var v = await Task.Run(() => Vault.Unlock(path, password));
        Open(v);
        if (HelloUnlock.HasStoredKey) HelloUnlock.Store(v.ExportKey());
    }

    /// <summary>Pulihkan vault dari Google Drive di perangkat ini.</summary>
    public async Task Restore(string password)
    {
        if (PendingRemoteBlob == null) return;
        var path = Config.VaultPath;
        await File.WriteAllBytesAsync(path, PendingRemoteBlob);
        try
        {
            var v = await Task.Run(() => Vault.Unlock(path, password));
            if (PendingAccountEmail != null) v.SetAccountEmail(PendingAccountEmail);
            PendingRemoteBlob = null;
            Open(v);
        }
        catch
        {
            try { File.Delete(path); } catch { }
            throw;
        }
    }

    public async Task UnlockWithHello()
    {
        var key = await HelloUnlock.Retrieve();
        var path = Config.VaultPath;
        var v = await Task.Run(() => Vault.UnlockWithKey(path, key));
        Open(v);
    }

    public void EnableHello(bool on)
    {
        if (on && _vault != null) HelloUnlock.Store(_vault.ExportKey());
        else HelloUnlock.Forget();
        Raise("data");
    }

    public void Lock()
    {
        _ = Sftp.Disconnect();
        foreach (var s in Sessions) s.Terminate();
        Tunnels.StopAll();
        _syncCts?.Cancel();
        Sessions.Clear();
        Workspaces.Clear();
        ActiveSessionId = null;
        ActiveWorkspaceId = null;
        _vault = null;
        Hosts = []; Groups = []; Keys = []; Credentials = []; Snippets = []; Forwards = []; Logs = []; Databases = [];
        Teams = []; TeamKeys = []; TeamInvites = []; TeamError = null;
        _teamTimer?.Stop();
        DbWorkspace = null;
        DbTabs.Clear();
        EditingHost = null;
        Selection.Clear();
        Dashboard.Reset();
        Admin.Close();
        Backups.StopTimer();
        _autoLocker.Stop();
        Raise("sessions");
        SetPhase(Phase.Locked);
    }

    private readonly AutoLocker _autoLocker = new();

    /// <summary>Terapkan ulang pilihan "Kunci otomatis" (dari halaman Akun).</summary>
    public void ApplyAutoLock()
    {
        if (_vault != null) { AutoLock.Remember(_vault.ExportKey()); _autoLocker.Start(_dq, Lock); }
        else _autoLocker.Stop();
    }

    private void Open(Vault v)
    {
        _vault = v;
        AutoLock.Remember(v.ExportKey());
        _autoLocker.Start(_dq, Lock);
        Reload();
        AccountEmail = v.AccountEmail();
        Sync = AccountEmail == null ? SyncKind.Off : SyncKind.Idle;
        SetPhase(Phase.Main);
        if (AccountEmail != null) SyncNow();
        _ = CheckForUpdates(false);
        StartTeamTimer();
        Backups.StartTimer();
        _ = Backups.RunDue();
    }

    public async Task CheckForUpdates(bool manual)
    {
        try
        {
            var u = await UpdateChecker.Check();
            Update = u;
            if (u != null) UpdateDismissed = false;
            Raise("update");
            if (manual && u == null) Flash(L.T("Djie Shell {} sudah versi terbaru", Config.Version));
        }
        catch
        {
            if (manual) Flash(L.T("Gagal memeriksa pembaruan"));
        }
    }

    private void Reload()
    {
        if (_vault == null) return;
        Teams = _vault.Teams();
        // Host tim ikut tampil di daftar host (read-only)
        Hosts = [.. _vault.Hosts(), .. _vault.TeamHosts()];
        Groups = [.. _vault.HostGroups()];
        TeamKeys = _vault.TeamKeys();
        Keys = _vault.Keys();
        Credentials = _vault.Credentials();
        Snippets = _vault.Snippets();
        Forwards = _vault.Forwards();
        Logs = _vault.Logs();
        Databases = _vault.Databases();
        // Notifikasi Dashboard aktif → pantau terus, ikut perubahan host
        if (Dashboard?.Alerts == true) Dashboard.Start();
    }

    // MARK: Dashboard

    public void SetDashboardAlerts(bool on)
    {
        if (on && !Notifier.Allowed)
        {
            Flash(L.T("Notifikasi diblokir — izinkan Djie Shell di Settings Windows → Sistem → Notifikasi"));
            return;
        }
        Dashboard.Alerts = on;
        if (on) { Dashboard.Monitoring = true; Dashboard.Start(); Flash(L.T("Notifikasi aktif — Dashboard memantau semua server di latar belakang")); }
        else if (Section != Section.Dashboard || !HomeShown) Dashboard.Stop();
        Raise("dashboard");
    }

    /// <summary>Nyalakan / matikan pemantauan status server di Dashboard (mematikan juga notifikasinya).</summary>
    public void SetDashboardMonitoring(bool on)
    {
        Dashboard.Monitoring = on;
        if (on) { Dashboard.Start(); Flash(L.T("Status server dipantau lagi")); }
        else
        {
            Dashboard.Alerts = false;
            Dashboard.Stop();
            Flash(L.T("Pemantauan status server dimatikan"));
        }
        Raise("dashboard");
    }

    /// <summary>Dialog "Jalankan perintah"; <paramref name="ids"/> kosong → semua server online (atau semua host).</summary>
    public RunManyModel NewRunMany(IEnumerable<string> ids)
    {
        var chosen = ids.ToHashSet();
        if (chosen.Count == 0) chosen = Dashboard.Tiles.Values.Where(t => t.State == ServerTile.Status.Online).Select(t => t.Id).ToHashSet();
        if (chosen.Count == 0) chosen = Hosts.Select(h => h.Id).ToHashSet();
        return new RunManyModel(this, chosen);
    }

    /// <summary>Setelah setiap perubahan data: muat ulang tampilan & jadwalkan sync.</summary>
    private void DataChanged()
    {
        Reload();
        Raise("data");
        foreach (var s in Sessions) s.PushConfig();
        ScheduleSync();
    }

    // MARK: Akun Google & sync

    private void SaveProfile(string? name, string? picture)
    {
        Settings.Set(Settings.ProfileName, name);
        Settings.Set(Settings.ProfilePicture, picture);
        ProfileName = name;
    }

    /// <summary>Login Google. Jika vault sudah ada di Drive (dan belum ada vault lokal), kembalikan true (perlu dipulihkan).</summary>
    public async Task<bool> SignInGoogle()
    {
        var r = await GoogleAuth.SignIn();
        SaveProfile(r.Name, r.Picture);
        PendingAccountEmail = r.Email;
        if (_vault != null)
        {
            _vault.SetAccountEmail(r.Email);
            AccountEmail = r.Email;
            Sync = SyncKind.Idle;
            Raise("sync");
            SyncNow();
            return false;
        }
        if (await DriveClient.Find() is { } file)
        {
            PendingRemoteBlob = await DriveClient.Download(file);
            return true;
        }
        return false;
    }

    public void DisconnectGoogle()
    {
        GoogleTokens.Forget();
        SaveProfile(null, null);
        try { _vault?.SetAccountEmail(null); } catch { }
        AccountEmail = null;
        _remoteFile = null;
        Sync = SyncKind.Off;
        Raise("sync");
    }

    /// <summary>Keluar: putuskan Google & kunci; jika deleteLocal, hapus vault & kunci Hello dari PC ini.</summary>
    public void SignOut(bool deleteLocal)
    {
        DisconnectGoogle();
        Lock();
        AutoLock.Forget(); // berikutnya harus master password lagi
        if (!deleteLocal) return;
        try { File.Delete(Config.VaultPath); } catch { }
        HelloUnlock.Forget();
        PendingRemoteBlob = null;
        PendingAccountEmail = null;
        SetPhase(Phase.Welcome);
    }

    private void ScheduleSync()
    {
        if (AccountEmail == null) return;
        _syncCts?.Cancel();
        var cts = _syncCts = new CancellationTokenSource();
        _ = Task.Delay(2500, cts.Token).ContinueWith(t => { if (!t.IsCanceled) _dq.TryEnqueue(() => _ = PerformSync(cts.Token)); });
    }

    public void SyncNow()
    {
        if (AccountEmail == null) return;
        _syncCts?.Cancel();
        var cts = _syncCts = new CancellationTokenSource();
        _ = PerformSync(cts.Token);
    }

    private async Task PerformSync(CancellationToken ct)
    {
        if (_vault == null) return;
        var vault = _vault;
        if (!GoogleTokens.HasRefreshToken) { Sync = SyncKind.NeedsLogin; Raise("sync"); return; }
        Sync = SyncKind.Syncing; Raise("sync");
        try
        {
            var remote = await DriveClient.Find();
            _remoteFile = remote;
            if (ct.IsCancellationRequested) return;
            if (remote != null)
            {
                var blob = await DriveClient.Download(remote);
                var outcome = vault.MergeRemote(blob);
                if (outcome.LocalChanged) { Reload(); Raise("data"); }
                if (outcome.RemoteOutdated) await DriveClient.Upload(vault.EncryptedBlob(), remote);
            }
            else
            {
                await DriveClient.Upload(vault.EncryptedBlob(), null);
            }
            Sync = SyncKind.Synced; LastSynced = DateTimeOffset.Now; SyncError = null;
            if (Teams.Length > 0) await SyncTeams();
        }
        catch (NotSignedInException) { Sync = SyncKind.NeedsLogin; }
        catch (Exception e) { Sync = SyncKind.Failed; SyncError = Errors.Text(e); }
        Raise("sync");
    }

    public string SyncStatusText => Sync switch
    {
        SyncKind.Off => L.T("Lokal saja"),
        SyncKind.Idle => L.T("Siap sync"),
        SyncKind.Syncing => L.T("Menyinkronkan…"),
        SyncKind.Synced => LastSynced is { } d && DateTimeOffset.Now - d < TimeSpan.FromMinutes(1) ? L.T("Tersinkron") : L.T("Sinkron {}", Ui.Relative(LastSynced ?? DateTimeOffset.Now)),
        SyncKind.Failed => L.T("Sync gagal — klik untuk ulang"),
        _ => L.T("Masuk ulang Google"),
    };

    // MARK: Navigasi

    public void Navigate(Section s)
    {
        // Menu samping "Database" = daftar koneksi; koneksi yang terbuka tetap ada sebagai tab
        if (s == Section.Database) DbWorkspace = null;
        Section = s;
        ActiveSessionId = null;
        Raise("nav");
    }

    public void ShowHome() { ActiveSessionId = null; Raise("nav"); }

    public void Edit(Host? h) { EditingHost = h; Raise("editing"); }

    public void ToggleSelect(string id)
    {
        if (!Selection.Remove(id)) Selection.Add(id);
        Raise("selection");
    }

    public void SetSelection(IEnumerable<string> ids) { Selection.Clear(); foreach (var i in ids) Selection.Add(i); Raise("selection"); }

    // MARK: Hosts

    public Host? Save(Host host)
    {
        if (_vault == null) return null;
        if (host.IsTeam()) { Flash(L.T("Host tim hanya bisa diubah admin tim")); return null; }
        try
        {
            var saved = _vault.UpsertHost(host);
            foreach (var s in Sessions.Where(s => s.Host.Id == saved.Id && s.ThemeId != saved.TerminalTheme)) s.ApplyTheme(saved.TerminalTheme);
            DataChanged();
            return saved;
        }
        catch (Exception e) { Flash(Errors.Text(e)); return null; }
    }

    public void Delete(Host host)
    {
        if (host.IsTeam()) { Flash(L.T("Host tim hanya bisa diubah admin tim")); return; }
        try { _vault?.DeleteHost(host.Id); } catch { }
        Selection.Remove(host.Id);
        if (EditingHost?.Id == host.Id) Edit(null);
        DataChanged();
    }

    // MARK: Grup host (hanya field Group host yang berubah; ikut sync per host)

    /// <summary>Grup lain yang sudah memakai nama ini (huruf besar/kecil diabaikan), selain <paramref name="except"/>.</summary>
    public string? GroupNamed(string name, string? except = null) =>
        Groups.FirstOrDefault(g => g == name.Trim() && g != except)
        ?? Groups.FirstOrDefault(g => string.Equals(g, name.Trim(), StringComparison.OrdinalIgnoreCase) && g != except);

    public bool RenameGroup(string old, string name)
    {
        try { _vault?.RenameGroup(old, name); DataChanged(); return true; }
        catch (Exception e) { Flash(Errors.Text(e)); return false; }
    }

    public void DeleteGroup(string name)
    {
        try { _vault?.DeleteGroup(name); DataChanged(); }
        catch (Exception e) { Flash(Errors.Text(e)); }
    }

    public void MoveToGroup(IEnumerable<string> hostIds, string? group)
    {
        var ids = hostIds.Where(id => HostById(id) is { } h && !h.IsTeam()).ToArray();
        if (ids.Length == 0) return;
        try { _vault?.MoveHostsToGroup(ids, string.IsNullOrWhiteSpace(group) ? null : group.Trim()); DataChanged(); }
        catch (Exception e) { Flash(Errors.Text(e)); }
    }

    public Host? HostById(string? id) => id == null ? null : Hosts.FirstOrDefault(h => h.Id == id);
    public SshKey? KeyById(string? id) => id == null ? null : Keys.FirstOrDefault(k => k.Id == id) ?? TeamKeys.FirstOrDefault(k => k.Id == id);
    /// <summary>Host pribadi saja (tanpa host tim).</summary>
    public Host[] OwnHosts => Hosts.Where(h => !h.IsTeam()).ToArray();

    // MARK: Keychain

    public SshKey GenerateKey(string label)
    {
        var k = _vault!.GenerateKey(label);
        DataChanged();
        return k;
    }

    public SshKey ImportKey(string label, string privateKey, string? passphrase)
    {
        var k = _vault!.ImportKey(label, privateKey, passphrase);
        DataChanged();
        return k;
    }

    public ImportedHost[] ImportCheck(ImportedHost[] hosts) => _vault?.ImportCheck(hosts) ?? hosts;

    public ImportReport ImportHosts(ImportedHost[] hosts)
    {
        var r = _vault!.ImportHosts(hosts);
        DataChanged();
        return r;
    }

    public void RenameKey(SshKey k, string label) { try { _vault?.RenameKey(k.Id, label); } catch { } DataChanged(); }
    public void DeleteKey(SshKey k) { try { _vault?.DeleteKey(k.Id); } catch { } DataChanged(); }

    // MARK: Identitas

    public Credential? CredentialById(string? id) => id == null ? null : Credentials.FirstOrDefault(c => c.Id == id);

    /// <summary>Simpan identitas; host yang memakainya ikut diperbarui oleh core.</summary>
    public Credential? Save(Credential c)
    {
        try { var saved = _vault!.UpsertCredential(c); DataChanged(); return saved; }
        catch (Exception e) { Flash(Errors.Text(e)); return null; }
    }

    public void Delete(Credential c) { try { _vault?.DeleteCredential(c.Id); } catch { } DataChanged(); }

    // MARK: Snippets

    public void Save(Snippet s) { try { _vault?.UpsertSnippet(s); DataChanged(); } catch (Exception e) { Flash(Errors.Text(e)); } }
    public void Delete(Snippet s) { try { _vault?.DeleteSnippet(s.Id); } catch { } DataChanged(); }

    public void RunInActiveSession(Snippet s) => ActiveSession?.Send(s.Command + "\r");

    // MARK: Port forwarding

    public void Save(PortForward f) { try { _vault?.UpsertForward(f); DataChanged(); } catch (Exception e) { Flash(Errors.Text(e)); } }

    public void Delete(PortForward f)
    {
        Tunnels.Stop(f.Id);
        try { _vault?.DeleteForward(f.Id); } catch { }
        DataChanged();
    }

    public void ToggleTunnel(PortForward f)
    {
        if (Tunnels.IsRunning(f.Id)) Tunnels.Stop(f.Id);
        else if (HostById(f.HostId) is { } h) Tunnels.Start(f, h, KeyById(h.KeyId), HostById(h.JumpHostId));
        else Flash(L.T("Host untuk aturan ini sudah tidak ada"));
    }

    // MARK: Database

    public void Save(DbConnection c) { try { _vault?.UpsertDatabase(c); DataChanged(); } catch (Exception e) { Flash(Errors.Text(e)); } }

    public void Delete(DbConnection c)
    {
        DbTabs.RemoveAll(w => w.Conn.Id == c.Id);
        if (DbWorkspace?.Conn.Id == c.Id) DbWorkspace = DbTabs.LastOrDefault();
        try { _vault?.DeleteDatabase(c.Id); } catch { }
        DataChanged();
    }

    /// <summary>Buka koneksi database sebagai tab. Sudah terbuka: pindah ke tab itu (kecuali <paramref name="duplicate"/>).</summary>
    public async Task OpenDatabase(DbConnection c, bool duplicate = false)
    {
        if (!duplicate && DbTabs.FirstOrDefault(w => w.Conn.Id == c.Id) is { } open)
        {
            ActivateDb(open);
            if (open.State == DbWorkspace.Status.Failed) await open.Connect(SshTarget(c.SshHostId));
            return;
        }
        var ws = new DbWorkspace(c);
        DbTabs.Add(ws);
        DbWorkspace = ws;
        Section = Section.Database;
        ActiveSessionId = null;
        Raise("nav");
        Raise("sessions");
        await ws.Connect(SshTarget(c.SshHostId));
        Raise("session");
    }

    /// <summary>Tambah tab database yang sudah tersambung (mis. tab SQL berisi definisi objek) lalu tampilkan.</summary>
    public void AddDbTab(DbWorkspace ws)
    {
        var at = DbWorkspace != null ? DbTabs.IndexOf(DbWorkspace) + 1 : DbTabs.Count;
        DbTabs.Insert(Math.Clamp(at, 0, DbTabs.Count), ws);
        ActivateDb(ws);
        Raise("sessions");
    }

    /// <summary>Tampilkan tab database.</summary>
    public void ActivateDb(DbWorkspace ws)
    {
        DbWorkspace = ws;
        Section = Section.Database;
        ActiveSessionId = null;
        Raise("nav");
        Raise("db");
    }

    /// <summary>Tutup tab database (default: yang aktif); pindah ke tab database sebelumnya bila ada.</summary>
    public void CloseDatabase(DbWorkspace? ws)
    {
        ws ??= DbWorkspace;
        if (ws == null) return;
        var idx = DbTabs.IndexOf(ws);
        DbTabs.Remove(ws);
        if (DbWorkspace == ws) DbWorkspace = DbTabs.Count == 0 ? null : DbTabs[Math.Clamp(idx - 1, 0, DbTabs.Count - 1)];
        Raise("db");
        Raise("sessions");
    }

    public void CloseDatabase() => CloseDatabase(null);

    /// <summary>Target SSH dari host tersimpan (untuk tunnel database & SFTP).</summary>
    public SshTarget? SshTarget(string? id)
    {
        if (HostById(id) is not { } h) return null;
        var k = KeyById(h.KeyId);
        return new SshTarget(h.Hostname, h.Port, h.Username,
            h.Auth == AuthMethod.Password ? h.Password : null,
            h.Auth == AuthMethod.Key ? k?.PrivateKey : null,
            h.Auth == AuthMethod.Key ? k?.Passphrase : null, true, h.Proxy);
    }

    // MARK: SFTP

    public async Task OpenSftp(Host h)
    {
        Section = Section.Sftp;
        ActiveSessionId = null;
        Raise("nav");
        await Sftp.Connect(h, KeyById(h.KeyId));
    }

    // MARK: Logs

    public string? LogStart(Host h)
    {
        try { var id = _vault?.StartLog(h.Id, h.Title(), h.Address()); Reload(); Raise("logs"); return id; } catch { return null; }
    }

    public void LogEnd(string? id, int? code)
    {
        if (id == null || _vault == null) return;
        try { _vault.FinishLog(id, code); } catch { }
        Reload();
        Raise("logs");
        ScheduleSync();
    }

#if DEBUG
    private async Task DemoDocker(string dk)
    {
        Navigate(Section.Docker);
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_DOCKER_QUERY") is { } q) Docker.Query = q;
        await Docker.Select(dk == "local" ? null : Hosts.FirstOrDefault(h => h.Label == dk)?.Id);
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_DOCKER_SELECT") is { } name && Docker.Containers.FirstOrDefault(c => c.Name == name) is { } c)
            Docker.Choose(c);
    }

    private async Task DemoBackup(DbConnection c)
    {
        await Task.Delay(1500);
        new Views.BackupDialog(c).Show();
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_BACKUP_RUN") == "1") await Backups.Backup(c);
    }

    private async Task DemoAdmin(string name)
    {
        if (Hosts.FirstOrDefault(h => h.Title() == name) is not { } h) return;
        if (Enum.TryParse<AdminModel.Tab>(Environment.GetEnvironmentVariable("DJIE_DEMO_ADMIN_TAB"), true, out var tab)) Admin.Current = tab;
        Navigate(Section.ServerAdmin);
        await Admin.Select(h.Id);
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_ADMIN_SERVICE") is { Length: > 0 } svc)
        {
            if (Admin.Current == AdminModel.Tab.Logs) Admin.ShowLogs(svc); else Admin.ChooseService(svc);
        }
    }

    private async Task DemoDashboard(string names)
    {
        Navigate(Section.Dashboard);
        // DJIE_DEMO_ALERTS=<file> : pantau di latar belakang, catat peringatan ke file (tanpa notifikasi)
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_ALERTS") is { Length: > 0 } alertLog)
        {
            Dashboard.Alerts = true;
            Dashboard.Start();
            foreach (var t in Dashboard.Tiles.Values)
                t.OnAlert = (title, body, key) => File.AppendAllText(alertLog, $"ALERT [{key}] {title} — {body}\n");
        }
        // DJIE_DEMO_RUNMANY=<perintah>, DJIE_DEMO_RUNMANY_LOG=<file> : buka dialog Jalankan perintah untuk semua host, jalankan, catat hasil
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_RUNMANY") is { Length: > 0 } cmd)
        {
            await Task.Delay(1500);
            var run = NewRunMany(Hosts.Select(h => h.Id));
            run.Command = cmd;
            new Views.RunManyDialog(run).Show();
            run.Run();
            if (Environment.GetEnvironmentVariable("DJIE_DEMO_RUNMANY_LOG") is { Length: > 0 } log)
            {
                while (run.Running) await Task.Delay(300);
                File.WriteAllText(log, $"RUNMANY ok={run.OkCount} fail={run.FailCount}\n{run.Report()}\n");
            }
            return;
        }
        var set = names.Split(',').ToHashSet();
        foreach (var h in Hosts.Where(h => set.Contains(h.Title()))) Dashboard.Selection.Add(h.Id);
        Raise("dashboard");
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_DASHBOARD_SPLIT") is not { } typed) return;
        await Task.Delay(3000);
        OpenSplit(Dashboard.SelectedIds, true);
        Dashboard.Selection.Clear();
        for (int i = 0; i < 60 && Sessions.Any(s => ActiveWorkspace?.Contains(s.Id) == true && s.State != TerminalSession.Status.Connected); i++) await Task.Delay(500);
        await Task.Delay(1500);
        ActiveSession?.Send(typed.Replace("\\r", "\r"));
    }

    private async Task DemoSplit(int n)
    {
        OpenLocalTerminal();
        if (ActiveSession is { } first && WrapActive() is { } w)
        {
            for (int i = 1; i < n; i++) w.Split(w.Panes()[^1], i % 2 == 1 ? SplitAxis.Columns : SplitAxis.Rows, true, NewSessionLike(first).Id);
            Show(w);
            Raise("sessions");
        }
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_BROADCAST") == "1") ToggleBroadcast();
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_SPLIT_TYPE") is { } typed)
        {
            // Tunggu semua panel tersambung (shell di VM bisa lambat)
            for (int i = 0; i < 60 && Sessions.Any(s => ActiveWorkspace?.Contains(s.Id) == true && s.State != TerminalSession.Status.Connected); i++) await Task.Delay(500);
            await Task.Delay(1500);
            ActiveSession?.Send(typed.Replace("\\r", "\r"));
        }
    }

    private async Task DemoStack(string list)
    {
        Navigate(Section.LocalServer);
        foreach (var id in (Environment.GetEnvironmentVariable("DJIE_DEMO_STACK_INSTALL") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            Stack.Install(id);
            while (Stack.Downloads.ContainsKey(id)) await Task.Delay(500);
        }
        foreach (var s in list.Split(',', StringSplitOptions.RemoveEmptyEntries)) await Stack.Toggle(s);
    }

    private async Task DemoTeam(string role)
    {
        Navigate(Section.Team);
        if (role == "admin")
        {
            if (!Teams.Any(t => t.IsOwner) && await CreateTeam(Environment.GetEnvironmentVariable("DJIE_DEMO_TEAM_NAME") ?? "Tim Infra"))
            {
                await ShareHosts(Teams.First(t => t.IsOwner), OwnHosts.Take(2).Select(h => h.Id));
                foreach (var e in (Environment.GetEnvironmentVariable("DJIE_DEMO_TEAM_INVITE") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                    await InviteToTeam(Teams.First(t => t.IsOwner), e);
            }
        }
        else
        {
            await RefreshInvites();
            if (TeamInvites.FirstOrDefault() is { } inv) await JoinTeam(inv.FileId);
        }
    }

    /// <summary>Demo SFTP: DJIE_DEMO_SFTP_DIR = folder server, DJIE_DEMO_SFTP_EDIT / _OPENWITH = nama file, DJIE_DEMO_SFTP_APPEND = teks ditambah lalu disimpan.</summary>
    private async Task DemoSftp(Host test)
    {
        await OpenSftp(test);
        for (int i = 0; i < 50 && Sftp.State != SftpModel.Status.Connected; i++) await Task.Delay(200);
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_SFTP_DIR") is { Length: > 0 } dir) await Sftp.OpenRemote(dir);
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_SFTP_EDIT") is { Length: > 0 } e && Sftp.RemoteItems.FirstOrDefault(x => x.Name == e) is { } ef)
        {
            await Sftp.OpenEditor(ef);
            if (Environment.GetEnvironmentVariable("DJIE_DEMO_SFTP_APPEND") is { Length: > 0 } add && Sftp.Editor is { } doc)
            {
                doc.Text += add + doc.LineEnding;
                await Sftp.SaveEditor(doc);
                Sftp.CloseEditor();
                await Sftp.OpenEditor(ef);
            }
        }
        if (Environment.GetEnvironmentVariable("DJIE_DEMO_SFTP_OPENWITH") is { Length: > 0 } o && Sftp.RemoteItems.FirstOrDefault(x => x.Name == o) is { } of)
            await Sftp.OpenWith(of, Environment.GetEnvironmentVariable("DJIE_DEMO_SFTP_APP"));
    }
#endif

    public void ClearLogs() { try { _vault?.ClearLogs(); } catch { } DataChanged(); }

    // MARK: Sesi

    /// <summary>Buka satu tab per host. `run` = perintah yang dikirim setelah tersambung.</summary>
    public void Connect(IEnumerable<string> ids, string? run = null)
    {
        var targets = ids.Select(HostById).OfType<Host>().ToList();
        if (targets.Count == 0) return;
        TerminalSession? first = null;
        foreach (var h in targets)
        {
            var s = new TerminalSession(h, KeyById(h.KeyId), HostById(h.JumpHostId), run, this);
            s.Changed += () => Raise("session");
            Sessions.Add(s);
            first ??= s;
        }
        ActiveSessionId = first!.Id;
        Selection.Clear();
        Raise("sessions");
        Raise("selection");
    }

    /// <summary>Buka tab terminal lokal (PowerShell / CMD / WSL).</summary>
    public void OpenLocalTerminal(LocalShell? shell = null, string? run = null)
    {
        shell ??= LocalShell.Default;
        var s = new TerminalSession(shell.AsHost(), null, null, run, this, shell);
        s.Changed += () => Raise("session");
        Sessions.Add(s);
        ActiveSessionId = s.Id;
        Raise("sessions");
    }

    public void Close(TerminalSession s)
    {
        if (WorkspaceOf(s.Id) is { } w && w.PaneOf(s.Id) is { } pane) { ClosePane(w, pane); return; }
        var entries = TabEntries();
        var idx = entries.IndexOf(s);
        s.Terminate();
        if (!Sessions.Remove(s)) return;
        if (ActiveSessionId == s.Id) ShowNeighbour(idx);
        Raise("sessions");
    }

    /// <summary>Tampilkan tab di sebelah kiri tab yang baru ditutup (atau beranda bila tidak ada tab lagi).</summary>
    private void ShowNeighbour(int closedIndex)
    {
        var entries = TabEntries();
        if (entries.Count == 0) { ActiveSessionId = null; return; }
        ShowEntry(entries[Math.Clamp(closedIndex - 1, 0, entries.Count - 1)]);
    }

    private void ShowEntry(object e)
    {
        if (e is TermWorkspace w) Show(w);
        else if (e is TerminalSession s) ActiveSessionId = s.Id;
    }

    public void Activate(TerminalSession s)
    {
        if (WorkspaceOf(s.Id) is { } w && w.PaneOf(s.Id) is { } pane) { FocusWorkspacePane(w, pane); return; }
        ActiveSessionId = s.Id;
        Raise("sessions");
        s.Focus();
    }

    public TerminalSession? ActiveSession => Sessions.FirstOrDefault(s => s.Id == ActiveSessionId);
    public TerminalSession? SessionById(Guid id) => Sessions.FirstOrDefault(s => s.Id == id);

    public void CloseActive()
    {
        if (ActiveWorkspace is { } w) ClosePane(w, w.Focused);
        else if (ActiveSession is { } s) Close(s);
    }

    /// <summary>Tab ke-n (Ctrl+Shift+1…9) menurut urutan di strip: tab sesi lalu workspace.</summary>
    public void FocusTab(int n)
    {
        if (n == 0) { ShowHome(); return; }
        var entries = TabEntries();
        if (n >= 1 && n <= entries.Count) ActivateEntry(entries[n - 1]);
    }

    public void CycleTab(int dir)
    {
        var entries = TabEntries();
        if (entries.Count == 0) return;
        var i = entries.IndexOf((object?)ActiveWorkspace ?? ActiveSession!);
        var next = i < 0 ? 0 : (i + dir + entries.Count) % entries.Count;
        ActivateEntry(entries[next]);
    }

    private void ActivateEntry(object e)
    {
        if (e is TermWorkspace w) ActivateWorkspace(w);
        else if (e is TerminalSession s) Activate(s);
    }

    public void SessionStatusChanged() => Raise("sessions");

    /// <summary>Sesi baru (belum ditampilkan) — sudah terdaftar di <see cref="Sessions"/>.</summary>
    private TerminalSession NewSession(Host h, LocalShell? local = null)
    {
        var s = local != null
            ? new TerminalSession(h, null, null, null, this, local)
            : new TerminalSession(h, KeyById(h.KeyId), HostById(h.JumpHostId), null, this);
        s.Changed += () => Raise("session");
        Sessions.Add(s);
        return s;
    }

    /// <summary>Sesi baru ke host / shell yang sama (koneksi terpisah).</summary>
    private TerminalSession NewSessionLike(TerminalSession src) =>
        src.Local is { } l ? NewSession(src.Host, l) : NewSession(HostById(src.Host.Id) ?? src.Host);

    // MARK: Workspace (panel terbagi) & broadcast

    /// <summary>Workspace yang terbuka — tampil sebagai tab setelah tab sesi biasa.</summary>
    public List<TermWorkspace> Workspaces { get; } = [];
    public Guid? ActiveWorkspaceId { get; private set; }
    public TermWorkspace? ActiveWorkspace => ActiveWorkspaceId is { } id ? Workspaces.FirstOrDefault(w => w.Id == id) : null;
    public TermWorkspace? WorkspaceOf(Guid sessionId) => Workspaces.FirstOrDefault(w => w.Contains(sessionId));
    /// <summary>Tidak ada tab terminal / workspace yang tampil (halaman menu samping).</summary>
    public bool HomeShown => ActiveSessionId == null && ActiveWorkspaceId == null;
    /// <summary>Broadcast menyala di workspace yang sedang tampil.</summary>
    public bool Broadcast => ActiveWorkspace?.Broadcast == true;
    /// <summary>Panel maksimal saat membuka banyak server sekaligus dari Dashboard (biaya WebView2 per panel).</summary>
    public const int MaxSplit = 9;
    /// <summary>Diisi halaman: cukup ruang untuk membagi panel ini (tiap panel minimal ~200 px)?</summary>
    public Func<TermWorkspace, WsPane, SplitAxis, bool>? PaneHasRoom { get; set; }

    /// <summary>Urutan tab di strip: sesi lepas (bukan di workspace), lalu workspace.</summary>
    public List<object> TabEntries() => [.. Sessions.Where(s => WorkspaceOf(s.Id) == null), .. Workspaces];

    private void Show(TermWorkspace w)
    {
        ActiveSessionId = w.Focused.SessionId;
        ActiveWorkspaceId = w.Id;
    }

    private string NextWorkspaceName()
    {
        var baseName = L.T("Workspace");
        for (int n = 1; ; n++)
        {
            var name = n == 1 ? baseName : $"{baseName} {n}";
            if (!Workspaces.Any(w => w.Name == name)) return name;
        }
    }

    /// <summary>Workspace baru dengan tata letak preset; panel kosong menampilkan pemilih host.</summary>
    public TermWorkspace NewWorkspace(WsPreset preset = WsPreset.One)
    {
        var w = new TermWorkspace(NextWorkspaceName(), TermWorkspace.Build(preset));
        Workspaces.Add(w);
        Show(w);
        Raise("sessions");
        return w;
    }

    public void ActivateWorkspace(TermWorkspace w)
    {
        Show(w);
        Raise("sessions");
        if (w.Focused.SessionId is { } id) SessionById(id)?.Focus();
    }

    public void RenameWorkspace(TermWorkspace w, string name)
    {
        name = name.Trim();
        if (name.Length == 0 || name == w.Name) return;
        w.Name = name;
        Raise("session");
    }

    /// <summary>Tutup workspace beserta semua sesinya (broadcast ikut mati).</summary>
    public void CloseWorkspace(TermWorkspace w)
    {
        var idx = TabEntries().IndexOf(w);
        w.Broadcast = false;
        foreach (var id in w.SessionIds.ToList())
            if (SessionById(id) is { } s) { s.Terminate(); Sessions.Remove(s); }
        Workspaces.Remove(w);
        if (ActiveWorkspaceId == w.Id) { ActiveWorkspaceId = null; ShowNeighbour(idx); }
        Raise("sessions");
    }

    /// <summary>Bubarkan workspace: semua sesinya menjadi tab biasa (koneksi tidak diputus).</summary>
    public void DissolveWorkspace(TermWorkspace w)
    {
        var focus = w.Focused.SessionId ?? w.SessionIds.Cast<Guid?>().FirstOrDefault();
        var wasActive = ActiveWorkspaceId == w.Id;
        w.Broadcast = false;
        Workspaces.Remove(w);
        if (wasActive) { ActiveWorkspaceId = null; ActiveSessionId = focus; }
        Raise("sessions");
        if (wasActive && focus is { } f) SessionById(f)?.Focus();
    }

    /// <summary>Panel yang diklik / dipilih jadi fokus (dan workspace-nya tampil).</summary>
    public void FocusWorkspacePane(TermWorkspace w, WsPane p, bool focusTerminal = true)
    {
        var switched = ActiveWorkspaceId != w.Id;
        var changed = switched || w.FocusedPaneId != p.Id;
        w.FocusedPaneId = p.Id;
        Show(w);
        if (switched) Raise("sessions");
        else if (changed) Raise("pane");
        if (focusTerminal && p.SessionId is { } id) SessionById(id)?.Focus();
    }

    /// <summary>Terminal di panel mendapat fokus (klik di dalamnya) → panel itu jadi fokus.</summary>
    public void FocusPane(Guid sessionId)
    {
        if (ActiveWorkspace is not { } w || w.PaneOf(sessionId) is not { } p || w.FocusedPaneId == p.Id) return;
        FocusWorkspacePane(w, p, false);
    }

    /// <summary>Bagi panel. duplicate: panel baru langsung tersambung ke host yang sama (sesi terpisah);
    /// tanpa itu (atau panel kosong) panel baru menampilkan pemilih host.</summary>
    public void SplitPane(TermWorkspace w, WsPane p, SplitAxis axis, bool duplicate = false)
    {
        if (PaneHasRoom?.Invoke(w, p, axis) == false)
        {
            Flash(L.T("Panel terlalu kecil untuk dibagi lagi (minimal {} px per panel)", (int)TermWorkspace.MinPane));
            return;
        }
        Guid? sid = duplicate && p.SessionId is { } id && SessionById(id) is { } src ? NewSessionLike(src).Id : null;
        var fresh = w.Split(p, axis, true, sid);
        w.MaximizedPaneId = null;
        w.FocusedPaneId = fresh.Id;
        Show(w);
        Raise("sessions");
    }

    /// <summary>Bagi tab / panel aktif (Ctrl+Shift+D). Tab biasa diubah menjadi workspace berisi tab itu + panel baru.</summary>
    public void SplitActive(SplitAxis axis, bool duplicate = true)
    {
        var w = ActiveWorkspace ?? WrapActive();
        if (w != null) SplitPane(w, w.Focused, axis, duplicate);
    }

    /// <summary>Jadikan tab aktif (sesi lepas) workspace berisi satu panel.</summary>
    private TermWorkspace? WrapActive()
    {
        if (ActiveSession is not { } s || WorkspaceOf(s.Id) != null) return null;
        var w = new TermWorkspace(NextWorkspaceName(), new WsPane { SessionId = s.Id });
        Workspaces.Add(w);
        return w;
    }

    /// <summary>Gabungkan tab lain ke samping panel aktif (tab aktif dijadikan workspace bila belum).</summary>
    public void SplitWith(TerminalSession other)
    {
        if (WorkspaceOf(other.Id) != null) return;
        var w = ActiveWorkspace ?? WrapActive();
        if (w == null) return;
        if (PaneHasRoom?.Invoke(w, w.Focused, SplitAxis.Columns) == false)
        {
            Flash(L.T("Panel terlalu kecil untuk dibagi lagi (minimal {} px per panel)", (int)TermWorkspace.MinPane));
            Show(w); Raise("sessions");
            return;
        }
        var fresh = w.Split(w.Focused, SplitAxis.Columns, true, other.Id);
        w.MaximizedPaneId = null;
        w.FocusedPaneId = fresh.Id;
        Show(w);
        Raise("sessions");
    }

    /// <summary>Panel baru ke host lain di samping panel aktif.</summary>
    public void SplitNew(Host h)
    {
        var w = ActiveWorkspace ?? WrapActive();
        if (w == null) return;
        if (PaneHasRoom?.Invoke(w, w.Focused, SplitAxis.Columns) == false)
        {
            Flash(L.T("Panel terlalu kecil untuk dibagi lagi (minimal {} px per panel)", (int)TermWorkspace.MinPane));
            Show(w); Raise("sessions");
            return;
        }
        var fresh = w.Split(w.Focused, SplitAxis.Columns, true, NewSession(h).Id);
        w.MaximizedPaneId = null;
        w.FocusedPaneId = fresh.Id;
        Show(w);
        Raise("sessions");
    }

    /// <summary>Buka host (atau shell lokal) di panel kosong.</summary>
    public void OpenInPane(TermWorkspace w, WsPane p, Host? h, LocalShell? local = null)
    {
        if (p.SessionId != null) return;
        var s = local != null ? NewSession(local.AsHost(), local) : NewSession(h!);
        p.SessionId = s.Id;
        w.FocusedPaneId = p.Id;
        Show(w);
        Raise("sessions");
    }

    /// <summary>Tutup panel beserta sesinya; panel terakhir menjadi panel kosong (workspace tetap terbuka).</summary>
    public void ClosePane(TermWorkspace w, WsPane p)
    {
        if (p.SessionId is { } id && SessionById(id) is { } s) { s.Terminate(); Sessions.Remove(s); }
        w.Remove(p);
        if (w.SessionIds.Count() < 2) w.Broadcast = false;
        if (ActiveWorkspaceId == w.Id) Show(w);
        Raise("sessions");
        if (ActiveWorkspaceId == w.Id && w.Focused.SessionId is { } f) SessionById(f)?.Focus();
    }

    /// <summary>Panel memenuhi workspace, atau kembali ke tata letak semula.</summary>
    public void ToggleMaximize(TermWorkspace w, WsPane p)
    {
        w.MaximizedPaneId = w.MaximizedPaneId == p.Id ? null : p.Id;
        w.FocusedPaneId = p.Id;
        Show(w);
        Raise("pane");
        if (p.SessionId is { } id) SessionById(id)?.Focus();
    }

    /// <summary>Terapkan preset. Sesi yang tidak kebagian panel menjadi tab biasa (tidak diputus).</summary>
    public void ApplyPreset(TermWorkspace w, WsPreset preset)
    {
        var overflow = w.ApplyPreset(preset);
        if (overflow.Count > 0) Flash(L.T("{} sesi dipindah ke tab tersendiri", overflow.Count));
        if (w.SessionIds.Count() < 2) w.Broadcast = false;
        Show(w);
        Raise("sessions");
    }

    /// <summary>Buka beberapa host sekaligus dalam satu workspace (dari Dashboard), opsional langsung broadcast.</summary>
    public void OpenSplit(IEnumerable<string> ids, bool broadcast)
    {
        const int max = MaxSplit;
        var all = ids.Select(HostById).OfType<Host>().ToList();
        if (all.Count == 0) return;
        if (all.Count > max) Flash(L.T("Workspace dibatasi {} panel — {} host lain tidak dibuka", max, all.Count - max));
        var hs = all.Take(max).ToList();
        var w = new TermWorkspace(NextWorkspaceName(), TermWorkspace.GridFor(hs.Count));
        var panes = w.Panes();
        for (int i = 0; i < hs.Count; i++) panes[i].SessionId = NewSession(hs[i]).Id;
        w.Broadcast = broadcast && hs.Count > 1;
        Workspaces.Add(w);
        Show(w);
        Raise("sessions");
    }

    /// <summary>
    /// Tempatkan sesi (tab biasa, atau panel dari workspace mana pun) pada panel target: tepi = bagi panel itu,
    /// tengah = tukar isi (isi lama panel target pindah ke asal sesi, atau menjadi tab bila sesi berasal dari tab).
    /// Sesi tidak diputus — hanya tempat tampilnya yang berubah.
    /// </summary>
    public void Dock(Guid sessionId, TermWorkspace target, WsPane? targetPane, DockZone zone)
    {
        if (SessionById(sessionId) is null) return;
        targetPane ??= target.Focused;
        var from = WorkspaceOf(sessionId);
        var fromPane = from?.PaneOf(sessionId);
        if (fromPane == targetPane) return;
        if (zone == DockZone.Center)
        {
            var displaced = targetPane.SessionId;
            if (fromPane != null)
            {
                fromPane.SessionId = displaced;
                // Pindah ke panel kosong di workspace lain: panel asal yang kini kosong dibuang
                if (displaced == null && from != target) from!.Remove(fromPane);
            }
            targetPane.SessionId = sessionId;
            target.FocusedPaneId = targetPane.Id;
        }
        else
        {
            var axis = zone is DockZone.Left or DockZone.Right ? SplitAxis.Columns : SplitAxis.Rows;
            if (PaneHasRoom?.Invoke(target, targetPane, axis) == false)
            {
                Flash(L.T("Panel terlalu kecil untuk dibagi lagi (minimal {} px per panel)", (int)TermWorkspace.MinPane));
                return;
            }
            if (fromPane != null) from!.Remove(fromPane);
            var fresh = target.Split(targetPane, axis, zone is DockZone.Right or DockZone.Bottom, sessionId);
            target.FocusedPaneId = fresh.Id;
        }
        target.MaximizedPaneId = null;
        if (from != null && from != target && from.SessionIds.Count() < 2) from.Broadcast = false;
        Show(target);
        Raise("sessions");
        SessionById(sessionId)?.Focus();
    }

    /// <summary>Seret tab ke terminal tab biasa yang tampil: tab itu dijadikan workspace lalu sesi ditempel di sana.</summary>
    public void DockIntoTab(TerminalSession host, Guid sessionId, DockZone zone)
    {
        if (host.Id == sessionId || WorkspaceOf(host.Id) != null) return;
        if (ActiveSessionId != host.Id) ActiveSessionId = host.Id;
        if (WrapActive() is not { } w) return;
        Dock(sessionId, w, w.Focused, zone == DockZone.Center ? DockZone.Right : zone);
    }

    /// <summary>Keluarkan panel dari workspace menjadi tab biasa (koneksi tetap hidup).</summary>
    public void DetachPane(TermWorkspace w, WsPane p)
    {
        if (p.SessionId is not { } id || SessionById(id) is not { } s) return;
        w.Remove(p);
        if (w.SessionIds.Count() < 2) w.Broadcast = false;
        // Tab baru tampil paling kanan di antara tab sesi
        Sessions.Remove(s);
        Sessions.Add(s);
        ActiveSessionId = s.Id;
        Raise("sessions");
        s.Focus();
    }

    /// <summary>Alt+panah: pindah fokus ke panel tetangga. false = tidak ada workspace/panel ke arah itu.</summary>
    public bool MoveFocus(string dir)
    {
        if (ActiveWorkspace is not { } w || w.Neighbour(w.Focused, dir) is not { } next) return false;
        if (w.MaximizedPaneId != null) w.MaximizedPaneId = next.Id;
        FocusWorkspacePane(w, next);
        return true;
    }

    public void ToggleMaximizeActive()
    {
        if (ActiveWorkspace is { } w && w.Panes().Count > 1) ToggleMaximize(w, w.Focused);
    }

    /// <summary>Ctrl+Shift+B: broadcast ke semua panel di workspace aktif, atau matikan.</summary>
    public void ToggleBroadcast()
    {
        if (ActiveWorkspace is not { } w || w.SessionIds.Count() < 2) return;
        SetBroadcast(w, !w.Broadcast, true);
    }

    /// <summary>Nyalakan / matikan broadcast. all = semua panel; tanpa itu hanya panel terpilih
    /// (bila belum ada yang dipilih, panel yang fokus dipilih).</summary>
    public void SetBroadcast(TermWorkspace w, bool on, bool all)
    {
        w.Broadcast = on;
        w.BroadcastAll = all;
        if (on && !all)
        {
            w.BroadcastPanes.RemoveWhere(id => w.Pane(id) is not { SessionId: not null });
            if (w.BroadcastPanes.Count == 0 && w.Focused.SessionId != null) w.BroadcastPanes.Add(w.Focused.Id);
        }
        Raise("sessions");
    }

    /// <summary>Tombol broadcast di header panel: ikutkan / keluarkan panel ini.</summary>
    public void TogglePaneBroadcast(TermWorkspace w, WsPane p)
    {
        if (p.SessionId == null) return;
        if (!w.Broadcast)
        {
            w.Broadcast = true;
            w.BroadcastAll = false;
            w.BroadcastPanes.Clear();
            w.BroadcastPanes.Add(p.Id);
            Flash(L.T("Broadcast panel terpilih: klik tombol broadcast di header panel lain untuk mengikutkannya"));
        }
        else if (w.BroadcastAll)
        {
            // Dari "semua panel": keluarkan panel ini saja
            w.BroadcastAll = false;
            w.BroadcastPanes.Clear();
            foreach (var x in w.Panes()) if (x != p && x.SessionId != null) w.BroadcastPanes.Add(x.Id);
        }
        else if (!w.BroadcastPanes.Remove(p.Id)) w.BroadcastPanes.Add(p.Id);
        if (!w.BroadcastAll && w.BroadcastPanes.Count == 0) w.Broadcast = false;
        Raise("sessions");
    }

    /// <summary>Panel yang ikut broadcast (dan ada panel lain penerima) menahan Enter untuk diperiksa.</summary>
    private void SyncBroadcastGuard()
    {
        foreach (var s in Sessions)
        {
            var w = WorkspaceOf(s.Id);
            var on = w != null && w.PaneOf(s.Id) is { } p && w.InBroadcast(p) && w.BroadcastSessions.Count > 1;
            s.SetGuard(on);
        }
    }

    /// <summary>Perintah yang berbahaya bila terkirim ke server yang salah.</summary>
    private static readonly System.Text.RegularExpressions.Regex RiskyCommand = new(
        @"\brm\s+(?:\S+\s+)*?(?:-[a-zA-Z]*[rRf][a-zA-Z]*|--(?:recursive|force))\b|\b(?:shutdown|reboot|poweroff|halt)\b|\bmkfs(?:\.\w+)?\b|\bdd\s+(?:\S+\s+)*?if=|\binit\s+[06]\b|:\(\)\s*\{",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    public static bool IsRiskyCommand(string line) => RiskyCommand.IsMatch(line);
    private bool _riskyAsking;

    /// <summary>
    /// Enter di panel broadcast (ditahan halaman terminal). <paramref name="line"/> = baris yang tampil di layar saat itu.
    /// Perintah berisiko → konfirmasi dulu; batal = tidak ada yang terkirim (baris tetap bisa diubah).
    /// </summary>
    public async Task GuardedEnter(TerminalSession source, string line, string data)
    {
        var w = WorkspaceOf(source.Id);
        var targets = w == null ? [] : w.BroadcastSessions.Select(SessionById).OfType<TerminalSession>()
            .Where(s => s.State != TerminalSession.Status.Disconnected).ToList();
        if (targets.Count > 1 && IsRiskyCommand(line + "\n" + data))
        {
            if (_riskyAsking) return;
            _riskyAsking = true;
            var cmd = (line.Trim() + " " + data.Replace("\r", " ").Replace("\n", " ").Trim()).Trim();
            if (cmd.Length > 300) cmd = cmd[..300] + "…";
            var names = string.Join(", ", targets.Select(t => t.Title));
            bool ok;
            try
            {
                ok = await Ui.Confirm(L.T("Kirim perintah berisiko ke {} server?", targets.Count),
                    L.T("Broadcast aktif. Perintah ini akan dijalankan di SEMUA panel yang ikut broadcast:\n\n{}\n\nServer: {}", cmd, names),
                    L.T("Kirim ke {} server", targets.Count));
            }
            catch { ok = false; }
            finally { _riskyAsking = false; }
            if (!ok)
            {
                Flash(L.T("Perintah tidak dikirim — ubah baris atau matikan broadcast dulu"));
                source.Focus();
                return;
            }
        }
        source.SendHeld(data);
        BroadcastInput(source, data);
        source.Focus();
    }

    // MARK: Workspace tersimpan

    public List<SavedWorkspace> SavedWorkspaces => WorkspaceStore.Load();

    /// <summary>Simpan tata letak & host tiap panel (tanpa password / isi terminal). Workspace yang dibuka dari simpanan
    /// menimpa simpanannya.</summary>
    public void SaveWorkspace(TermWorkspace w)
    {
        SavedNode Dto(WsNode n) => n switch
        {
            WsSplit sp => new SavedNode { Split = sp.Axis == SplitAxis.Columns ? "columns" : "rows", Ratio = Math.Round(sp.Ratio, 4), A = Dto(sp.A), B = Dto(sp.B) },
            WsPane p when p.SessionId is { } id && SessionById(id) is { } s =>
                s.Local is { } l ? new SavedNode { Shell = l.Id } : new SavedNode { Host = s.Host.Id },
            _ => new SavedNode(),
        };
        var list = WorkspaceStore.Load();
        var saved = list.FirstOrDefault(x => x.Id == w.SavedId);
        if (saved == null)
        {
            saved = new SavedWorkspace { Id = Guid.NewGuid().ToString("N") };
            list.Add(saved);
        }
        saved.Name = w.Name;
        saved.SavedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        saved.Root = Dto(w.Root);
        WorkspaceStore.Store(list);
        w.SavedId = saved.Id;
        Flash(L.T("Workspace “{}” disimpan", w.Name));
        Raise("session");
    }

    public void DeleteSavedWorkspace(string id)
    {
        var list = WorkspaceStore.Load();
        list.RemoveAll(x => x.Id == id);
        WorkspaceStore.Store(list);
        foreach (var w in Workspaces.Where(w => w.SavedId == id)) w.SavedId = null;
        Raise("session");
    }

    /// <summary>Buka workspace tersimpan. connect=false: hanya tata letak (panel kosong dengan pemilih host).
    /// Bila sudah terbuka, workspace itu yang ditampilkan.</summary>
    public void OpenSavedWorkspace(SavedWorkspace sw, bool connect)
    {
        if (Workspaces.FirstOrDefault(w => w.SavedId == sw.Id) is { } open) { ActivateWorkspace(open); return; }
        var missing = 0;
        WsNode Build(SavedNode? n)
        {
            if (n?.Split is { } axis && n.A != null && n.B != null)
            {
                var sp = new WsSplit(axis == "rows" ? SplitAxis.Rows : SplitAxis.Columns, Build(n.A), Build(n.B), Math.Clamp(n.Ratio, 0.05, 0.95));
                sp.A.Parent = sp; sp.B.Parent = sp;
                return sp;
            }
            var pane = new WsPane();
            if (!connect || n == null) return pane;
            if (n.Host != null)
            {
                if (HostById(n.Host) is { } h) pane.SessionId = NewSession(h).Id;
                else missing++;
            }
            else if (n.Shell != null)
            {
                if (LocalShell.Available.FirstOrDefault(x => x.Id == n.Shell) is { } sh) pane.SessionId = NewSession(sh.AsHost(), sh).Id;
                else missing++;
            }
            return pane;
        }
        var w = new TermWorkspace(sw.Name, Build(sw.Root)) { SavedId = sw.Id };
        Workspaces.Add(w);
        Show(w);
        Raise("sessions");
        if (missing > 0) Flash(L.T("{} host di workspace ini sudah tidak ada — panelnya dibiarkan kosong", missing));
    }

    /// <summary>Balasan otomatis terminal (laporan posisi kursor, atribut perangkat, warna OSC, fokus) — bukan ketikan, jadi tidak di-broadcast.</summary>
    private static readonly System.Text.RegularExpressions.Regex TerminalReply = new(
        @"^(\x1b\[\??[0-9;]*[Rcn]|\x1b\[[>=?][0-9;]*c|\x1b\][0-9]+;[^\x07\x1b]*(\x07|\x1b\\)|\x1b\[[IO]|\x1b\[\??[0-9;]*\$y|\x1bP[^\x1b]*\x1b\\)+$");
    public static bool IsTerminalReply(string data) => data.Length >= 3 && data[0] == '\x1b' && TerminalReply.IsMatch(data);

    /// <summary>Teruskan ketikan dari satu panel ke panel lain di workspace-nya (saat broadcast menyala).</summary>
    public void BroadcastInput(TerminalSession source, string data)
    {
        if (IsTerminalReply(data) || WorkspaceOf(source.Id) is not { Broadcast: true } w) return;
        // Hanya panel yang ikut broadcast yang mengirim, dan hanya ke panel lain yang ikut
        if (w.PaneOf(source.Id) is not { } from || !w.InBroadcast(from)) return;
        foreach (var id in w.BroadcastSessions)
            if (id != source.Id && SessionById(id) is { State: not TerminalSession.Status.Disconnected } s) s.WriteInput(data);
    }

    public void HandleTerminalShortcut(string k)
    {
        switch (k)
        {
            case "split": SplitActive(SplitAxis.Columns); break;
            case "splitDown": SplitActive(SplitAxis.Rows); break;
            case "maximize": ToggleMaximizeActive(); break;
            case "paneLeft": case "paneRight": case "paneUp": case "paneDown":
                // Tidak ada panel ke arah itu: teruskan Alt+panah ke shell seperti biasa
                if (!MoveFocus(k[4..]))
                    ActiveSession?.WriteInput(k switch { "paneLeft" => "\x1b[1;3D", "paneRight" => "\x1b[1;3C", "paneUp" => "\x1b[1;3A", _ => "\x1b[1;3B" });
                break;
            case "broadcast": ToggleBroadcast(); break;
            case "nextTab": CycleTab(1); break;
            case "prevTab": CycleTab(-1); break;
            case "close": CloseActive(); break;
            case "lock": Lock(); break;
            default:
                if (k.StartsWith("tab") && int.TryParse(k[3..], out var n)) FocusTab(n);
                break;
        }
    }

    public void PushAutocompleteConfig() { foreach (var s in Sessions) s.PushConfig(); }

    public int OnlineCount => Sessions.Where(s => s.State == TerminalSession.Status.Connected).Select(s => s.Host.Id).Distinct().Count();

    // MARK: Tim

    /// <summary>Login Google sudah mengizinkan drive.file (dibutuhkan untuk file Tim).</summary>
    public bool TeamReady =>
#if DEBUG
        Environment.GetEnvironmentVariable("DJIE_TEST_DRIVE_TOKEN") != null ||
#endif
        AccountEmail != null && GoogleTokens.HasDriveFileScope;

    private static async Task<string> DriveToken()
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("DJIE_TEST_DRIVE_TOKEN") is { } t) return t;
#endif
        return await GoogleTokens.ValidAccessToken();
    }

    private string? TeamEmail
    {
        get
        {
#if DEBUG
            if (Environment.GetEnvironmentVariable("DJIE_TEST_DRIVE_EMAIL") is { } e) return e;
#endif
            if (AccountEmail == null) { TeamError = L.T("Masuk dengan Google dulu untuk memakai Tim"); Raise("team"); }
            return AccountEmail;
        }
    }

    /// <summary>Jalankan operasi Tim dengan token Google; error tampil di halaman Tim.</summary>
    private async Task<T?> TeamCall<T>(Func<Vault, string, Task<T>> op, bool quiet = false) where T : class
    {
        if (_vault is not { } vault) return null;
        if (!quiet) { TeamBusy = true; Raise("team"); }
        try
        {
            var r = await op(vault, await DriveToken());
            if (!quiet) TeamError = null;
            Reload();
            Raise("data");
            return r;
        }
        catch (CoreException.GoogleScope e) { GoogleTokens.MarkDriveFileScope(false); TeamError = Errors.Text(e); }
        catch (Exception e) when (e is NotSignedInException or CoreException.GoogleAuth) { Sync = SyncKind.NeedsLogin; Raise("sync"); TeamError = Errors.Text(new CoreException.GoogleAuth()); }
        catch (Exception e) { if (!quiet) TeamError = Errors.Text(e); }
        finally { if (!quiet) TeamBusy = false; Raise("team"); }
        return null;
    }

    public async Task<bool> CreateTeam(string name)
    {
        if (TeamEmail is not { } email) return false;
        var ok = await TeamCall((v, t) => v.TeamCreate(t, name, email)) != null;
        if (ok) Flash(L.T("Tim {} dibuat", name));
        return ok;
    }

    public async Task<bool> InviteToTeam(TeamInfo team, string email)
    {
        var ok = await TeamCall((v, t) => v.TeamInvite(t, team.Id, email)) != null;
        if (ok) Flash(L.T("Undangan dikirim ke {}", email));
        return ok;
    }

    public async Task RemoveFromTeam(TeamInfo team, string email)
    {
        if (await TeamCall((v, t) => v.TeamRemoveMember(t, team.Id, email)) != null) Flash(L.T("{} dikeluarkan · kunci tim diganti", email));
    }

    public Task ShareHosts(TeamInfo team, IEnumerable<string> ids) => TeamCall((v, t) => v.TeamShareHosts(t, team.Id, ids.ToArray()));

    public async Task RefreshInvites()
    {
        if (await TeamCall((v, t) => v.TeamFindInvites(t), quiet: true) is { } list) { TeamInvites = list; Raise("team"); }
    }

    public async Task<bool> JoinTeam(string fileOrLink)
    {
        if (TeamEmail is not { } email) return false;
        var id = FileIdFrom(fileOrLink);
        if (await TeamCall((v, t) => v.TeamJoin(t, id, email)) is not { } info) return false;
        TeamInvites = TeamInvites.Where(i => i.FileId != id).ToArray();
        Flash(info.Status == TeamStatus.Active ? L.T("Bergabung ke {}", info.Name) : L.T("Bergabung ke {} · menunggu admin", info.Name));
        Raise("team");
        return true;
    }

    public async Task LeaveTeam(TeamInfo team)
    {
        if (await TeamCall<object>(async (v, t) => { await v.TeamLeave(t, team.Id); return team; }) != null)
            Flash(team.IsOwner ? L.T("Tim {} dihapus", team.Name) : L.T("Keluar dari {}", team.Name));
    }

    /// <summary>Sinkron semua tim (diam-diam; error per tim tampil di kartunya).</summary>
    public async Task SyncTeams()
    {
        if (!TeamReady || Teams.Length == 0) return;
        await TeamCall<object>(async (v, t) => await v.TeamSync(t), quiet: true);
    }

    /// <summary>Minta izin drive.file: login ulang Google dengan scope baru.</summary>
    public async Task GrantTeamAccess()
    {
        try
        {
            await SignInGoogle();
            TeamError = GoogleTokens.HasDriveFileScope ? null : L.T("Izin Google Drive belum dicentang. Coba lagi dan centang izin Drive.");
        }
        catch (AuthCancelledException) { }
        catch (Exception e) { TeamError = Errors.Text(e); }
        Raise("team");
    }

    /// <summary>Terima id file atau link Google Drive (…/d/&lt;id&gt;/… atau ?id=&lt;id&gt;).</summary>
    public static string FileIdFrom(string text)
    {
        var t = text.Trim();
        var m = System.Text.RegularExpressions.Regex.Match(t, @"/d/([A-Za-z0-9_-]+)");
        if (m.Success) return m.Groups[1].Value;
        m = System.Text.RegularExpressions.Regex.Match(t, @"[?&]id=([A-Za-z0-9_-]+)");
        return m.Success ? m.Groups[1].Value : t;
    }

    private void StartTeamTimer()
    {
        _teamTimer?.Stop();
        _teamTimer = _dq.CreateTimer();
        var secs = 60.0;
#if DEBUG
        if (double.TryParse(Environment.GetEnvironmentVariable("DJIE_TEAM_SYNC_SECS"), out var d)) secs = d;
#endif
        _teamTimer.Interval = TimeSpan.FromSeconds(secs);
        _teamTimer.Tick += (s, e) => { if (Phase == Phase.Main) _ = SyncTeams(); };
        _teamTimer.Start();
    }

    public void Flash(string message)
    {
        Toast = message;
        Raise("toast");
        _ = Task.Delay(2600).ContinueWith(_ => _dq.TryEnqueue(() => { if (Toast == message) { Toast = null; Raise("toast"); } }));
    }
}

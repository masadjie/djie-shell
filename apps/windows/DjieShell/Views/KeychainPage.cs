using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using uniffi.djie_core;

namespace DjieShell.Views;

/// <summary>SSH key tersimpan terenkripsi di vault: generate Ed25519, import, ganti nama, salin public key.</summary>
internal sealed class KeychainPage : PageBase
{
    private readonly StackPanel _list = Ui.Col(10);
    private readonly StackPanel _identities = Ui.Col(10);

    public KeychainPage() : base("data")
    {
        var header = Ui.Header(L.T("Keychain"), L.T("Identitas login dan SSH key tersimpan terenkripsi di vault. Pilih di host lewat Credentials."),
            Ui.Secondary(L.T("Identitas baru"), G.Person, () => _ = IdentityDialog(CredentialExt.Blank())),
            Ui.Secondary(L.T("Import"), G.Download, () => _ = ImportDialog()),
            Ui.Primary(L.T("Generate Key"), G.Sparkle, () => _ = GenerateDialog()));
        Children.Add(Ui.Scroll(Ui.Col(22, header,
            Ui.Col(10, Ui.Text(L.T("Identitas"), 15, FontWeights.SemiBold), _identities),
            Ui.Col(10, Ui.Text("SSH Key", 15, FontWeights.SemiBold), _list))));
        Render();
    }

    protected override void Render()
    {
        RenderIdentities();
        _list.Children.Clear();
        if (M.Keys.Length == 0)
        {
            _list.Children.Add(Ui.EmptyState(G.Key, L.T("Belum ada SSH key"), L.T("Generate key Ed25519 baru atau import dari %USERPROFILE%\\.ssh."),
                Ui.Primary(L.T("Generate Key"), G.Sparkle, () => _ = GenerateDialog())));
            return;
        }
        for (int i = 0; i < M.Keys.Length; i++)
        {
            var row = KeyRow(M.Keys[i]);
            _list.Children.Add(row);
            Ui.StaggerIn(row, i);
        }
    }

    private void RenderIdentities()
    {
        _identities.Children.Clear();
        if (M.Credentials.Length == 0)
        {
            var hint = Ui.Columns("Auto,*,Auto", 14, Ui.TintIcon(G.Person, "#3FD0B4", 40, 16, 11),
                Ui.Col(2, Ui.Text(L.T("Belum ada identitas"), 13, FontWeights.SemiBold),
                    Ui.Secondary(L.T("Simpan username dan password atau SSH key sekali, lalu pilih di banyak host. Ganti password di satu tempat, semua host ikut."), 12, true)),
                Ui.Secondary(L.T("Buat identitas"), G.Add, () => _ = IdentityDialog(CredentialExt.Blank())));
            _identities.Children.Add(Ui.HoverCard(hint, 14));
            return;
        }
        for (int i = 0; i < M.Credentials.Length; i++)
        {
            var row = IdentityRow(M.Credentials[i]);
            _identities.Children.Add(row);
            Ui.StaggerIn(row, i);
        }
    }

    private FrameworkElement IdentityRow(Credential c)
    {
        var used = M.OwnHosts.Count(h => h.CredentialId == c.Id);
        var info = Ui.Col(3,
            Ui.Row(8, Ui.Text(c.Title(), 14, FontWeights.SemiBold), used > 0 ? Ui.Pill(L10n.English && used == 1 ? "1 host" : L.T("{} host", used)) : null),
            Ui.Text(c.Summary(), 11, fg: Theme.Text2, mono: true));
        var edit = Ui.IconBtn(G.Edit, L.T("Edit"), () => _ = IdentityDialog(c));
        var del = Ui.IconBtn(G.Delete, L.T("Hapus identitas"), async () =>
        {
            var msg = used > 0
                ? L.T("{} host yang memakai identitas ini tetap bisa login dengan username dan kredensial terakhirnya, tapi tidak lagi ikut berubah.", used)
                : L.T("Tindakan ini tidak bisa dibatalkan.");
            if (await Ui.Confirm(L.T("Hapus identitas “{}”?", c.Title()), msg)) M.Delete(c);
        }, Theme.Brush("#E5484D"));
        var row = Ui.Columns("Auto,*,Auto", 14, Ui.TintIcon(G.Person, "#3FD0B4", 40, 16, 11), info, Ui.Row(4, edit, del));
        var card = Ui.HoverCard(row, 14);
        card.DoubleTapped += (_, _) => _ = IdentityDialog(c);
        return card;
    }

    /// <summary>Buat atau ubah identitas. Mengembalikan identitas yang tersimpan, atau null bila dibatalkan.</summary>
    public static async Task<Credential?> IdentityDialog(Credential original)
    {
        var m = App.Model;
        var isNew = string.IsNullOrEmpty(original.Id);
        var c = original;
        var label = Ui.Field(L.T("Label (mis. Deploy kantor)"), c.Label);
        var user = Ui.Field("Username", c.Username);
        var pw = new PasswordBox { PlaceholderText = "Password", Password = c.Password ?? "", PasswordRevealMode = PasswordRevealMode.Peek };
        var keys = new ComboBox { PlaceholderText = L10n.English ? "Choose SSH key" : "Pilih SSH key", HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var k in m.Keys) keys.Items.Add($"{k.Label} · {k.KeyType}");
        keys.SelectedIndex = Array.FindIndex(m.Keys, k => k.Id == c.KeyId);
        var pwHint = Ui.Secondary(L.T("Kosongkan jika ingin mengetik password saat connect."), 11.5, true);
        var noKeys = Ui.Secondary(L.T("Belum ada SSH key di vault. Buat atau impor dulu di halaman ini."), 11.5, true);
        var agent = Ui.Secondary(L.T("Memakai SSH agent Windows (OpenSSH Authentication Agent / Pageant)."), 12, true);
        var detail = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var authBox = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        void ShowAuth()
        {
            authBox.Content = Ui.Segmented(["Password", "SSH Key", "Agent"], (int)c.Auth, i => { c = c with { Auth = (AuthMethod)i }; ShowAuth(); });
            detail.Content = c.Auth switch
            {
                AuthMethod.Password => Ui.Col(6, pw, pwHint),
                AuthMethod.Key => m.Keys.Length == 0 ? noKeys : keys,
                _ => agent,
            };
        }
        ShowAuth();
        var used = isNew ? 0 : m.OwnHosts.Count(h => h.CredentialId == original.Id);
        var content = Ui.Col(10, Ui.Secondary(L.T("Username dan cara login yang bisa dipilih di banyak host."), 13, true),
            label, user, authBox, detail,
            used > 0 ? Ui.Secondary(L.T("{} host memakai identitas ini dan ikut berubah saat disimpan.", used), 11.5, true) : null);
        content.Width = 420;
        var error = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false, IsOpen = false };
        content.Children.Add(error);
        var d = Ui.Dialog(isNew ? L.T("Identitas baru") : L.T("Edit identitas"), content, L.T("Simpan"));
        Credential? saved = null;
        d.PrimaryButtonClick += (_, a) =>
        {
            var key = keys.SelectedIndex >= 0 && keys.SelectedIndex < m.Keys.Length ? m.Keys[keys.SelectedIndex].Id : null;
            var item = c with
            {
                Label = label.Text.Trim(),
                Username = user.Text.Trim(),
                Password = c.Auth == AuthMethod.Password && pw.Password.Length > 0 ? pw.Password : null,
                KeyId = c.Auth == AuthMethod.Key ? key : null,
            };
            string? problem = item.Username.Length == 0 ? L.T("Username wajib diisi")
                : item.Auth == AuthMethod.Key && item.KeyId == null ? L.T("Pilih SSH key dulu") : null;
            if (problem != null) { error.Message = problem; error.IsOpen = true; a.Cancel = true; return; }
            saved = m.Save(item);
            if (saved == null) a.Cancel = true;
        };
        await d.ShowAsync();
        return saved;
    }

    private FrameworkElement KeyRow(SshKey k)
    {
        var icon = Ui.TintIcon(G.Key, "#F59E0B", 40, 16, 11);
        var used = M.Hosts.Count(h => h.KeyId == k.Id);
        var title = Ui.Text(k.Label, 14, FontWeights.SemiBold);
        var titleBox = new Grid { Children = { title } };
        title.DoubleTapped += (_, _) => StartRename(titleBox, k);
        ToolTipService.SetToolTip(title, L.T("Klik dua kali untuk ganti nama"));
        var info = Ui.Col(3,
            Ui.Row(8, titleBox, Ui.Badge(k.KeyType.Replace("ssh-", "").ToUpperInvariant(), Theme.Accent2), used > 0 ? Ui.Pill(L10n.English && used == 1 ? "1 host" : L.T("{} host", used)) : null),
            Ui.Text(k.Fingerprint, 11, fg: Theme.Text2, mono: true).With(t => t.IsTextSelectionEnabled = true));
        var copy = Ui.Secondary(L.T("Salin public key"), G.Copy, () => { Ui.CopyText(k.PublicKey); M.Flash(L.T("Public key disalin")); });
        var rename = Ui.IconBtn(G.Rename, L.T("Ganti nama"), () => StartRename(titleBox, k));
        var del = Ui.IconBtn(G.Delete, L.T("Hapus key"), async () =>
        {
            var msg = used > 0 ? L.T("Key ini dipakai {} host. Host tersebut tidak bisa login dengan key sampai kamu memilih key lain.", used) : L.T("Key akan dihapus dari vault di semua perangkat.");
            if (await Ui.Confirm(L.T("Hapus “{}”?", k.Label), msg)) M.DeleteKey(k);
        }, Theme.Brush("#E5484D"));
        var row = Ui.Columns("Auto,*,Auto", 14, icon, info, Ui.Row(4, copy, rename, del));
        var card = Ui.HoverCard(row, 14);
        card.ContextFlyout = new MenuFlyout
        {
            Items =
            {
                new MenuFlyoutItem { Text = L.T("Salin public key") }.With(i => i.Click += (_, _) => { Ui.CopyText(k.PublicKey); M.Flash(L.T("Public key disalin")); }),
                new MenuFlyoutItem { Text = L.T("Salin fingerprint") }.With(i => i.Click += (_, _) => Ui.CopyText(k.Fingerprint)),
            }
        };
        return card;
    }

    private void StartRename(Grid box, SshKey k)
    {
        var tb = new TextBox { Text = k.Label, MinWidth = 200 };
        void Commit()
        {
            var v = tb.Text.Trim();
            if (v.Length > 0 && v != k.Label) M.RenameKey(k, v); else Render();
        }
        tb.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter) Commit();
            else if (e.Key == Windows.System.VirtualKey.Escape) Render();
        };
        tb.LostFocus += (_, _) => Commit();
        box.Children.Clear();
        box.Children.Add(tb);
        tb.Loaded += (_, _) => { tb.Focus(FocusState.Programmatic); tb.SelectAll(); };
    }

    private async Task GenerateDialog()
    {
        var label = Ui.Field(L.T("Label (mis. Laptop kantor)"), Environment.MachineName);
        var content = Ui.Col(10, Ui.Secondary(L.T("Membuat pasangan key Ed25519 baru — cepat, aman, dan didukung semua server modern."), 13, true), label);
        var d = Ui.Dialog(L.T("Generate SSH key"), content, L.T("Generate"));
        if (await d.ShowAsync() != ContentDialogResult.Primary) return;
        SshKey k;
        try { k = M.GenerateKey(label.Text.Trim().Length == 0 ? "key" : label.Text.Trim()); }
        catch (Exception e) { M.Flash(Errors.Text(e)); return; }
        var pub = new TextBox { Text = k.PublicKey, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontFamily = Theme.MonoFont, FontSize = 11.5 };
        var done = Ui.Dialog(L.T("Key berhasil dibuat"), Ui.Col(10,
            Ui.Secondary(L.T("Tambahkan public key ini ke ~/.ssh/authorized_keys di server."), 13, true), pub), L.T("Salin & tutup"), L.T("Tutup"));
        if (await done.ShowAsync() == ContentDialogResult.Primary) { Ui.CopyText(k.PublicKey); M.Flash(L.T("Public key disalin")); }
    }

    private async Task ImportDialog()
    {
        var label = Ui.Field("Label");
        var key = new TextBox { PlaceholderText = "-----BEGIN OPENSSH PRIVATE KEY-----", AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, FontFamily = Theme.MonoFont, FontSize = 11, Height = 150 };
        var pass = new PasswordBox { PlaceholderText = L.T("Passphrase (jika ada)") };
        var error = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false, IsOpen = false };
        var pick = Ui.Secondary(L.T("Pilih file…"), G.Folder, async () =>
        {
            var p = new Windows.Storage.Pickers.FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(p, App.Window!.Hwnd);
            p.FileTypeFilter.Add("*");
            var f = await p.PickSingleFileAsync();
            if (f == null) return;
            try
            {
                key.Text = await File.ReadAllTextAsync(f.Path);
                if (label.Text.Length == 0) label.Text = Path.GetFileNameWithoutExtension(f.Name);
            }
            catch (Exception e) { error.Message = e.Message; error.IsOpen = true; }
        });
        var content = Ui.Col(10, Ui.Secondary(L.T("Pilih file private key (mis. %USERPROFILE%\\.ssh\\id_ed25519) atau tempel isinya. Format OpenSSH."), 13, true),
            label, key, pass, pick, error);
        content.Width = 460;
        var d = Ui.Dialog(L.T("Import SSH key"), content, L.T("Import"));
        d.PrimaryButtonClick += (s, a) =>
        {
            try
            {
                M.ImportKey(label.Text.Trim().Length == 0 ? "key" : label.Text.Trim(), key.Text, pass.Password.Length == 0 ? null : pass.Password);
                M.Flash(L.T("Key berhasil diimport"));
            }
            catch (Exception e) { error.Message = Errors.Text(e); error.IsOpen = true; a.Cancel = true; }
        };
        await d.ShowAsync();
    }
}

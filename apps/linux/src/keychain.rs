//! Keychain: generate, import, salin public key, ganti nama, dan hapus SSH key.

use adw::prelude::*;
use djie_core::{AuthMethod, Credential, SshKey};
use gtk::{gio, glib};

use crate::ctx::{self, Ctx};
use crate::page;

pub fn build(ctx: &Ctx) -> gtk::Widget {
    let import = gtk::Button::builder().build();
    import.set_child(Some(&adw::ButtonContent::builder().icon_name("document-open-symbolic").label(tr!("Import")).build()));
    let c = ctx.clone();
    import.connect_clicked(move |_| import_dialog(&c));
    let generate = gtk::Button::builder().build();
    generate.set_child(Some(&adw::ButtonContent::builder().icon_name("list-add-symbolic").label(tr!("Generate Key")).build()));
    generate.add_css_class("suggested-action");
    let c = ctx.clone();
    generate.connect_clicked(move |_| generate_dialog(&c));

    let identity = gtk::Button::builder().build();
    identity.set_child(Some(&adw::ButtonContent::builder().icon_name("contact-new-symbolic").label(tr!("Identitas baru")).build()));
    let c = ctx.clone();
    identity.connect_clicked(move |_| identity_dialog(&c, ctx::blank_credential(), |_| {}));

    let (root, body) = page::scaffold(
        &tr!("Keychain"),
        &tr!("Identitas login dan SSH key tersimpan terenkripsi di vault. Pilih di host lewat Credentials."),
        &[identity.upcast(), import.upcast(), generate.upcast()],
    );

    let c = ctx.clone();
    let b = body.clone();
    ctx.on_change(move || render(&c, &b));
    root
}

fn render(ctx: &Ctx, body: &gtk::Box) {
    page::clear(body);
    body.append(&identities(ctx));
    let heading = gtk::Label::builder().label("SSH Key").xalign(0.0).margin_top(12).build();
    heading.add_css_class("heading");
    body.append(&heading);
    let keys = ctx.keys();
    if keys.is_empty() {
        body.append(
            &adw::StatusPage::builder()
                .icon_name("dialog-password-symbolic")
                .title(tr!("Belum ada SSH key"))
                .description(tr!("Generate key Ed25519 baru atau import dari ~/.ssh."))
                .vexpand(true)
                .build(),
        );
        return;
    }
    let hosts = ctx.hosts();
    let list = gtk::ListBox::new();
    list.add_css_class("boxed-list");
    list.set_selection_mode(gtk::SelectionMode::None);
    for k in keys {
        let used = hosts.iter().filter(|h| h.key_id.as_deref() == Some(k.id.as_str())).count();
        let usage = if used == 0 { tr!("Belum dipakai") } else { tr!("Dipakai {} host", used) };
        let row = adw::ActionRow::builder()
            .title(glib::markup_escape_text(&k.label))
            .subtitle(glib::markup_escape_text(&format!("{} · {} · {usage}", k.key_type, k.fingerprint)))
            .build();
        row.set_subtitle_lines(2);
        let icon = gtk::Image::from_icon_name(if k.passphrase.is_some() { "channel-secure-symbolic" } else { "dialog-password-symbolic" });
        row.add_prefix(&icon);

        let copy = gtk::Button::builder().icon_name("edit-copy-symbolic").tooltip_text(tr!("Salin public key")).valign(gtk::Align::Center).build();
        copy.add_css_class("flat");
        let (c, pubkey) = (ctx.clone(), k.public_key.clone());
        copy.connect_clicked(move |_| {
            ctx::copy_text(&pubkey);
            c.toast(&tr!("Public key disalin"));
        });
        row.add_suffix(&copy);

        let rename = gtk::Button::builder().icon_name("document-edit-symbolic").tooltip_text(tr!("Ganti nama")).valign(gtk::Align::Center).build();
        rename.add_css_class("flat");
        let (c, key) = (ctx.clone(), k.clone());
        rename.connect_clicked(move |_| rename_dialog(&c, &key));
        row.add_suffix(&rename);

        let del = gtk::Button::builder().icon_name("user-trash-symbolic").tooltip_text(tr!("Hapus")).valign(gtk::Align::Center).build();
        del.add_css_class("flat");
        let (c, key) = (ctx.clone(), k.clone());
        del.connect_clicked(move |_| delete_dialog(&c, &key, used));
        row.add_suffix(&del);
        list.append(&row);
    }
    body.append(&list);
}

/// Daftar identitas (username + password / key yang bisa dipakai banyak host).
fn identities(ctx: &Ctx) -> gtk::Widget {
    let group = adw::PreferencesGroup::builder().title(tr!("Identitas")).build();
    let creds = ctx.credentials();
    if creds.is_empty() {
        let row = adw::ActionRow::builder()
            .title(tr!("Belum ada identitas"))
            .subtitle(tr!("Simpan username dan password atau SSH key sekali, lalu pilih di banyak host. Ganti password di satu tempat, semua host ikut."))
            .build();
        row.set_subtitle_lines(3);
        row.add_prefix(&gtk::Image::from_icon_name("contact-new-symbolic"));
        let add = gtk::Button::builder().label(tr!("Buat identitas")).valign(gtk::Align::Center).build();
        let c = ctx.clone();
        add.connect_clicked(move |_| identity_dialog(&c, ctx::blank_credential(), |_| {}));
        row.add_suffix(&add);
        group.add(&row);
        return group.upcast();
    }
    let hosts = ctx.hosts();
    for cr in creds {
        let used = hosts.iter().filter(|h| h.credential_id.as_deref() == Some(cr.id.as_str())).count();
        let usage = if used == 0 { tr!("Belum dipakai") } else { tr!("Dipakai {} host", used) };
        let row = adw::ActionRow::builder()
            .title(glib::markup_escape_text(&ctx::credential_title(&cr)))
            .subtitle(glib::markup_escape_text(&format!("{} · {usage}", ctx::credential_summary(&cr))))
            .activatable(true)
            .build();
        row.add_prefix(&gtk::Image::from_icon_name("avatar-default-symbolic"));
        let (c, item) = (ctx.clone(), cr.clone());
        row.connect_activated(move |_| identity_dialog(&c, item.clone(), |_| {}));
        let edit = gtk::Button::builder().icon_name("document-edit-symbolic").tooltip_text(tr!("Edit")).valign(gtk::Align::Center).build();
        edit.add_css_class("flat");
        let (c, item) = (ctx.clone(), cr.clone());
        edit.connect_clicked(move |_| identity_dialog(&c, item.clone(), |_| {}));
        row.add_suffix(&edit);
        let del = gtk::Button::builder().icon_name("user-trash-symbolic").tooltip_text(tr!("Hapus")).valign(gtk::Align::Center).build();
        del.add_css_class("flat");
        let (c, item) = (ctx.clone(), cr.clone());
        del.connect_clicked(move |_| {
            let body = if used > 0 {
                tr!("{} host yang memakai identitas ini tetap bisa login dengan username dan kredensial terakhirnya, tapi tidak lagi ikut berubah.", used)
            } else {
                tr!("Tindakan ini tidak bisa dibatalkan.")
            };
            let (c2, id) = (c.clone(), item.id.clone());
            c.confirm_delete(&tr!("Hapus identitas “{}”?", ctx::credential_title(&item)), &body, &tr!("Hapus"), move || {
                if let Some(v) = c2.vault() {
                    match v.delete_credential(id.clone()) {
                        Ok(()) => c2.changed(),
                        Err(e) => c2.error(e),
                    }
                }
            });
        });
        row.add_suffix(&del);
        group.add(&row);
    }
    group.upcast()
}

/// Buat atau ubah identitas. `on_saved` menerima identitas yang tersimpan (mis. untuk langsung dipilih di host).
pub fn identity_dialog(ctx: &Ctx, original: Credential, on_saved: impl Fn(Credential) + 'static) {
    let is_new = original.id.is_empty();
    let d = adw::AlertDialog::new(
        Some(&if is_new { tr!("Identitas baru") } else { tr!("Edit identitas") }),
        Some(&tr!("Username dan cara login yang bisa dipilih di banyak host.")),
    );
    let list = gtk::ListBox::new();
    list.add_css_class("boxed-list");
    list.set_selection_mode(gtk::SelectionMode::None);
    let label = adw::EntryRow::builder().title(tr!("Label (mis. Deploy kantor)")).text(&original.label).build();
    let user = adw::EntryRow::builder().title(tr!("Username")).text(&original.username).build();
    let auth = adw::ComboRow::builder().title(tr!("Autentikasi")).model(&gtk::StringList::new(&["Password", "SSH Key", "Agent"])).build();
    auth.set_selected(match original.auth {
        AuthMethod::Password => 0,
        AuthMethod::Key => 1,
        AuthMethod::Agent => 2,
    });
    let pass = adw::PasswordEntryRow::builder().title(tr!("Password")).text(original.password.as_deref().unwrap_or("")).build();
    let keys = ctx.keys();
    let names: Vec<String> = keys.iter().map(|k| format!("{} · {}", k.label, k.key_type)).collect();
    let refs: Vec<&str> = names.iter().map(String::as_str).collect();
    let key_row = adw::ComboRow::builder().title(tr!("Pilih SSH key")).model(&gtk::StringList::new(&refs)).build();
    if let Some(i) = original.key_id.as_deref().and_then(|id| keys.iter().position(|k| k.id == id)) {
        key_row.set_selected(i as u32);
    }
    let note = adw::ActionRow::builder().build();
    note.add_css_class("dim-label");
    note.set_subtitle_lines(3);
    for w in [label.upcast_ref::<gtk::Widget>(), user.upcast_ref(), auth.upcast_ref(), pass.upcast_ref(), key_row.upcast_ref(), note.upcast_ref()] {
        list.append(w);
    }
    let used = if is_new { 0 } else { ctx.hosts().iter().filter(|h| h.credential_id.as_deref() == Some(original.id.as_str())).count() };
    let content = gtk::Box::new(gtk::Orientation::Vertical, 8);
    content.append(&list);
    if used > 0 {
        let info = gtk::Label::builder().label(tr!("{} host memakai identitas ini dan ikut berubah saat disimpan.", used)).wrap(true).xalign(0.0).build();
        info.add_css_class("dim-label");
        info.add_css_class("caption");
        content.append(&info);
    }
    d.set_extra_child(Some(&content));
    d.add_responses(&[("cancel", &tr!("Batal")), ("ok", &tr!("Simpan"))]);
    d.set_response_appearance("ok", adw::ResponseAppearance::Suggested);
    d.set_default_response(Some("ok"));
    d.set_close_response("cancel");

    let no_keys = keys.is_empty();
    let sync = {
        let (d, user, auth, pass, key_row, note) = (d.clone(), user.clone(), auth.clone(), pass.clone(), key_row.clone(), note.clone());
        move || {
            let s = auth.selected();
            pass.set_visible(s == 0);
            key_row.set_visible(s == 1 && !no_keys);
            note.set_subtitle(&match s {
                0 => tr!("Kosongkan jika ingin mengetik password saat connect."),
                1 if no_keys => tr!("Belum ada SSH key. Buat atau impor dulu di halaman Keychain."),
                1 => String::new(),
                _ => tr!("Memakai SSH agent sistem (mis. ssh-agent, GNOME Keyring, 1Password)."),
            });
            note.set_visible(!note.subtitle().unwrap_or_default().is_empty());
            let ok = !user.text().trim().is_empty() && (s != 1 || !no_keys);
            d.set_response_enabled("ok", ok);
        }
    };
    sync();
    let s = sync.clone();
    auth.connect_selected_notify(move |_| s());
    let s = sync.clone();
    user.connect_changed(move |_| s());

    let c = ctx.clone();
    d.connect_response(None, move |_, r| {
        if r != "ok" {
            return;
        }
        let auth = match auth.selected() {
            1 => AuthMethod::Key,
            2 => AuthMethod::Agent,
            _ => AuthMethod::Password,
        };
        let item = Credential {
            label: label.text().trim().to_string(),
            username: user.text().trim().to_string(),
            auth,
            password: if auth == AuthMethod::Password { Some(pass.text().to_string()).filter(|p| !p.is_empty()) } else { None },
            key_id: if auth == AuthMethod::Key { keys.get(key_row.selected() as usize).map(|k| k.id.clone()) } else { None },
            ..original.clone()
        };
        let Some(v) = c.vault() else { return };
        match v.upsert_credential(item) {
            Ok(saved) => {
                c.changed();
                on_saved(saved);
            }
            Err(e) => c.error(e),
        }
    });
    d.present(Some(&ctx.window));
}

fn delete_dialog(ctx: &Ctx, k: &SshKey, used: usize) {
    let body = if used > 0 {
        tr!("{} host yang memakai key ini akan kehilangan key-nya.", used)
    } else {
        tr!("Tindakan ini tidak bisa dibatalkan.")
    };
    let d = adw::AlertDialog::new(Some(&tr!("Hapus key “{}”?", k.label)), Some(&body));
    d.add_responses(&[("cancel", &tr!("Batal")), ("delete", &tr!("Hapus"))]);
    d.set_response_appearance("delete", adw::ResponseAppearance::Destructive);
    let (c, id) = (ctx.clone(), k.id.clone());
    d.connect_response(None, move |_, r| {
        if r == "delete"
            && let Some(v) = c.vault() {
                match v.delete_key(id.clone()) {
                    Ok(()) => c.changed(),
                    Err(e) => c.error(e),
                }
            }
    });
    d.present(Some(&ctx.window));
}

fn rename_dialog(ctx: &Ctx, k: &SshKey) {
    let d = adw::AlertDialog::new(Some(&tr!("Ganti nama")), None);
    let e = gtk::Entry::builder().text(&k.label).activates_default(true).build();
    let e2 = e.clone();
    d.set_extra_child(Some(&e));
    d.add_responses(&[("cancel", &tr!("Batal")), ("ok", &tr!("Simpan"))]);
    d.set_response_appearance("ok", adw::ResponseAppearance::Suggested);
    d.set_default_response(Some("ok"));
    let (c, id) = (ctx.clone(), k.id.clone());
    d.connect_response(None, move |_, r| {
        let name = e.text().trim().to_string();
        if r == "ok" && !name.is_empty()
            && let Some(v) = c.vault() {
                match v.rename_key(id.clone(), name) {
                    Ok(()) => c.changed(),
                    Err(e) => c.error(e),
                }
            }
    });
    d.present(Some(&ctx.window));
    e2.grab_focus();
}

fn generate_dialog(ctx: &Ctx) {
    let d = adw::AlertDialog::new(
        Some(&tr!("Generate SSH key")),
        Some(&tr!("Membuat pasangan key Ed25519 baru — cepat, aman, dan didukung semua server modern.")),
    );
    let e = gtk::Entry::builder().placeholder_text(tr!("Label (mis. Laptop kantor)")).activates_default(true).build();
    let e2 = e.clone();
    d.set_extra_child(Some(&e));
    d.add_responses(&[("cancel", &tr!("Batal")), ("ok", &tr!("Generate"))]);
    d.set_response_appearance("ok", adw::ResponseAppearance::Suggested);
    d.set_default_response(Some("ok"));
    let c = ctx.clone();
    d.connect_response(None, move |_, r| {
        if r != "ok" {
            return;
        }
        let label = e.text().trim().to_string();
        let label = if label.is_empty() { "Djie Shell".to_string() } else { label };
        let Some(v) = c.vault() else { return };
        match v.generate_key(label) {
            Ok(k) => {
                c.changed();
                show_public_key(&c, &k);
            }
            Err(err) => c.toast(&tr!("Gagal membuat key: {}", crate::i18n::msg(&err.to_string()))),
        }
    });
    d.present(Some(&ctx.window));
    e2.grab_focus();
}

fn show_public_key(ctx: &Ctx, k: &SshKey) {
    let d = adw::AlertDialog::new(
        Some(&tr!("Key berhasil dibuat")),
        Some(&tr!("Tambahkan public key ini ke ~/.ssh/authorized_keys di server.")),
    );
    let l = gtk::Label::builder().label(&k.public_key).wrap(true).wrap_mode(gtk::pango::WrapMode::Char).selectable(true).xalign(0.0).build();
    l.add_css_class("djie-pubkey");
    d.set_extra_child(Some(&l));
    d.add_responses(&[("close", &tr!("Tutup")), ("copy", &tr!("Salin & tutup"))]);
    d.set_response_appearance("copy", adw::ResponseAppearance::Suggested);
    d.set_default_response(Some("copy"));
    let (c, pubkey) = (ctx.clone(), k.public_key.clone());
    d.connect_response(None, move |_, r| {
        if r == "copy" {
            ctx::copy_text(&pubkey);
            c.toast(&tr!("Public key disalin"));
        }
    });
    d.present(Some(&ctx.window));
}

fn import_dialog(ctx: &Ctx) {
    let dialog = adw::Dialog::builder().title(tr!("Import SSH key")).content_width(520).content_height(560).build();
    let page = adw::PreferencesPage::new();
    let group = adw::PreferencesGroup::builder()
        .description(tr!("Pilih file private key (mis. ~/.ssh/id_ed25519) atau tempel isinya. Format OpenSSH."))
        .build();
    let label = adw::EntryRow::builder().title(tr!("Label")).build();
    let pass = adw::PasswordEntryRow::builder().title(tr!("Passphrase (jika ada)")).build();
    group.add(&label);
    group.add(&pass);
    page.add(&group);

    let g2 = adw::PreferencesGroup::builder().title(tr!("Private key")).build();
    let text = gtk::TextView::builder().monospace(true).wrap_mode(gtk::WrapMode::Char).top_margin(10).bottom_margin(10).left_margin(10).right_margin(10).build();
    text.buffer().set_text("");
    let frame = gtk::Frame::new(None);
    let scroll = gtk::ScrolledWindow::builder().child(&text).min_content_height(180).build();
    frame.set_child(Some(&scroll));
    g2.add(&frame);
    let pick = gtk::Button::builder().halign(gtk::Align::Start).margin_top(8).build();
    pick.set_child(Some(&adw::ButtonContent::builder().icon_name("folder-open-symbolic").label(tr!("Pilih file…")).build()));
    g2.add(&pick);
    page.add(&g2);

    {
        let (ctx, text, label) = (ctx.clone(), text.clone(), label.clone());
        pick.connect_clicked(move |_| {
            let fd = gtk::FileDialog::builder().title(tr!("Pilih private key (bukan file .pub)")).modal(true).build();
            let ssh_dir = gio::File::for_path(crate::config::home().join(".ssh"));
            fd.set_initial_folder(Some(&ssh_dir));
            let (text, label) = (text.clone(), label.clone());
            fd.open(Some(&ctx.window), gio::Cancellable::NONE, move |res| {
                let Ok(file) = res else { return };
                if let Some(path) = file.path() {
                    match std::fs::read_to_string(&path) {
                        Ok(s) => {
                            text.buffer().set_text(&s);
                            if label.text().is_empty()
                                && let Some(n) = path.file_name() {
                                    label.set_text(&n.to_string_lossy());
                                }
                        }
                        Err(e) => text.buffer().set_text(&format!("# {e}")),
                    }
                }
            });
        });
    }

    let header = adw::HeaderBar::new();
    let ok = gtk::Button::with_label(&tr!("Import"));
    ok.add_css_class("suggested-action");
    header.pack_end(&ok);
    {
        let (ctx, dialog) = (ctx.clone(), dialog.clone());
        ok.connect_clicked(move |_| {
            let buf = text.buffer();
            let pem = buf.text(&buf.start_iter(), &buf.end_iter(), false).to_string();
            if pem.trim().is_empty() {
                return ctx.toast(&tr!("Tempel private key atau pilih file dulu"));
            }
            let l = label.text().trim().to_string();
            let l = if l.is_empty() { "Key".to_string() } else { l };
            let pp = pass.text().to_string();
            let Some(v) = ctx.vault() else { return };
            match v.import_key(l.clone(), pem, if pp.is_empty() { None } else { Some(pp) }) {
                Ok(_) => {
                    dialog.close();
                    ctx.toast(&tr!("Key “{}” diimport", l));
                    ctx.changed();
                }
                Err(e) => ctx.error(e),
            }
        });
    }

    let view = adw::ToolbarView::new();
    view.add_top_bar(&header);
    view.set_content(Some(&page));
    dialog.set_child(Some(&view));
    dialog.present(Some(&ctx.window));
}

// ---- Buat / impor key di dalam dialog lain (mis. editor host) ----

/// Generate RSA 4096 lewat `ssh-keygen` (core hanya membuat Ed25519), hasilnya private key OpenSSH.
pub fn generate_rsa_pem(label: &str) -> Result<String, String> {
    let dir = crate::config::data_dir().join(format!("keygen-{}", uuid::Uuid::new_v4()));
    std::fs::create_dir_all(&dir).map_err(|e| e.to_string())?;
    crate::config::set_mode(&dir, 0o700);
    let path = dir.join("id_rsa");
    let clean: String = label.chars().filter(|c| c.is_ascii_graphic()).collect();
    let comment = if clean.is_empty() { "djie-shell".to_string() } else { format!("{clean}@djie-shell") };
    let mut cmd = if crate::config::in_flatpak() {
        let mut c = std::process::Command::new("flatpak-spawn");
        c.args(["--host", "ssh-keygen"]);
        c
    } else {
        std::process::Command::new("ssh-keygen")
    };
    cmd.args(["-q", "-t", "rsa", "-b", "4096", "-N", "", "-C", &comment, "-f"]).arg(&path);
    let res = match cmd.output() {
        Ok(o) if o.status.success() => std::fs::read_to_string(&path).map_err(|e| e.to_string()),
        Ok(o) => Err(String::from_utf8_lossy(&o.stderr).trim().to_string()),
        Err(e) if e.kind() == std::io::ErrorKind::NotFound => Err(tr!("ssh-keygen tidak ditemukan — pasang paket openssh-client")),
        Err(e) => Err(e.to_string()),
    };
    let _ = std::fs::remove_dir_all(&dir);
    res
}

#[derive(Clone, Copy, PartialEq, Eq)]
enum NewKeyKind {
    Ed25519,
    Rsa,
    Import,
}

/// Halaman "SSH key baru" untuk `adw::NavigationView`: label, lalu Generate Ed25519 / RSA 4096
/// atau Import (tempel / pilih file + passphrase). `on_saved` dipanggil dengan key yang tersimpan
/// di vault (public key sudah disalin ke clipboard); `on_back` = batal tanpa menyimpan.
pub fn creator_page(ctx: &Ctx, default_label: &str, on_saved: impl Fn(SshKey) + 'static, on_back: impl Fn() + 'static) -> adw::NavigationPage {
    let page = adw::PreferencesPage::new();

    let g_label = adw::PreferencesGroup::builder().description(tr!("Key disimpan terenkripsi di vault dan langsung dipilih untuk host ini.")).build();
    let label = adw::EntryRow::builder().title(tr!("Label")).text(default_label).build();
    g_label.add(&label);
    page.add(&g_label);

    // Cara membuat: tombol berkelompok
    let g_kind = adw::PreferencesGroup::builder().title(tr!("Cara")).build();
    let kinds = gtk::Box::new(gtk::Orientation::Horizontal, 0);
    kinds.add_css_class("linked");
    kinds.set_halign(gtk::Align::Start);
    let b_ed = gtk::ToggleButton::with_label(&tr!("Generate Ed25519"));
    let b_rsa = gtk::ToggleButton::with_label(&tr!("Generate RSA 4096"));
    let b_imp = gtk::ToggleButton::with_label(&tr!("Import"));
    b_rsa.set_group(Some(&b_ed));
    b_imp.set_group(Some(&b_ed));
    b_ed.set_active(true);
    for b in [&b_ed, &b_rsa, &b_imp] {
        kinds.append(b);
    }
    g_kind.add(&kinds);
    let kind_hint = crate::widgets::hint("");
    kind_hint.set_wrap(true);
    kind_hint.set_xalign(0.0);
    kind_hint.set_margin_top(8);
    g_kind.add(&kind_hint);
    page.add(&g_kind);

    // Import: tempel atau pilih file + passphrase
    let g_imp = adw::PreferencesGroup::builder()
        .title(tr!("Private key"))
        .description(tr!("Pilih file private key (mis. ~/.ssh/id_ed25519) atau tempel isinya. Format OpenSSH."))
        .build();
    let text = gtk::TextView::builder().monospace(true).wrap_mode(gtk::WrapMode::Char).top_margin(10).bottom_margin(10).left_margin(10).right_margin(10).build();
    let frame = gtk::Frame::new(None);
    frame.set_child(Some(&gtk::ScrolledWindow::builder().child(&text).min_content_height(160).build()));
    g_imp.add(&frame);
    let pick = gtk::Button::builder().halign(gtk::Align::Start).margin_top(8).margin_bottom(8).build();
    pick.set_child(Some(&adw::ButtonContent::builder().icon_name("folder-open-symbolic").label(tr!("Pilih file…")).build()));
    g_imp.add(&pick);
    let pass = adw::PasswordEntryRow::builder().title(tr!("Passphrase (jika ada)")).build();
    let pass_list = gtk::ListBox::new();
    pass_list.add_css_class("boxed-list");
    pass_list.set_selection_mode(gtk::SelectionMode::None);
    pass_list.append(&pass);
    g_imp.add(&pass_list);
    page.add(&g_imp);

    let kind = std::rc::Rc::new(std::cell::Cell::new(NewKeyKind::Ed25519));
    let save = gtk::Button::with_label(&tr!("Buat key"));
    save.add_css_class("suggested-action");
    let sync = {
        let (kind, kind_hint, g_imp, save, b_rsa, b_imp) = (kind.clone(), kind_hint.clone(), g_imp.clone(), save.clone(), b_rsa.clone(), b_imp.clone());
        move || {
            let k = if b_imp.is_active() {
                NewKeyKind::Import
            } else if b_rsa.is_active() {
                NewKeyKind::Rsa
            } else {
                NewKeyKind::Ed25519
            };
            kind.set(k);
            g_imp.set_visible(k == NewKeyKind::Import);
            kind_hint.set_label(&match k {
                NewKeyKind::Ed25519 => tr!("Membuat pasangan key Ed25519 baru — cepat, aman, dan didukung semua server modern."),
                NewKeyKind::Rsa => tr!("RSA 4096 untuk server lama yang belum mendukung Ed25519. Dibuat dengan ssh-keygen di komputer ini."),
                NewKeyKind::Import => tr!("Pakai key yang sudah ada, mis. dari ~/.ssh."),
            });
            save.set_label(&if k == NewKeyKind::Import { tr!("Import") } else { tr!("Buat key") });
        }
    };
    sync();
    for b in [&b_ed, &b_rsa, &b_imp] {
        let s = sync.clone();
        b.connect_toggled(move |b| {
            if b.is_active() {
                s();
            }
        });
    }
    {
        let (ctx, text, label) = (ctx.clone(), text.clone(), label.clone());
        pick.connect_clicked(move |_| {
            let fd = gtk::FileDialog::builder().title(tr!("Pilih private key (bukan file .pub)")).modal(true).build();
            fd.set_initial_folder(Some(&gio::File::for_path(crate::config::home().join(".ssh"))));
            let (text, label) = (text.clone(), label.clone());
            fd.open(Some(&ctx.window), gio::Cancellable::NONE, move |res| {
                let Some(path) = res.ok().and_then(|f| f.path()) else { return };
                match std::fs::read_to_string(&path) {
                    Ok(s) => {
                        text.buffer().set_text(&s);
                        if let Some(n) = path.file_name() {
                            label.set_text(&n.to_string_lossy());
                        }
                    }
                    Err(e) => text.buffer().set_text(&format!("# {e}")),
                }
            });
        });
    }

    let header = adw::HeaderBar::new();
    header.set_show_back_button(false);
    let back = gtk::Button::new();
    back.set_child(Some(&adw::ButtonContent::builder().icon_name("go-previous-symbolic").label(tr!("Kembali ke host")).build()));
    back.connect_clicked(move |_| on_back());
    header.pack_start(&back);
    header.pack_end(&save);
    let spinner = gtk::Spinner::new();
    header.pack_end(&spinner);

    let on_saved = std::rc::Rc::new(on_saved);
    {
        let ctx = ctx.clone();
        save.connect_clicked(move |b| {
            let Some(v) = ctx.vault() else { return };
            let l = label.text().trim().to_string();
            let l = if l.is_empty() { "Djie Shell".to_string() } else { l };
            let done = {
                let (ctx, on_saved) = (ctx.clone(), on_saved.clone());
                move |res: Result<SshKey, String>, imported: bool| match res {
                    Ok(k) => {
                        ctx::copy_text(&k.public_key);
                        ctx.toast(&if imported { tr!("Key “{}” diimport · public key disalin ke clipboard", k.label) } else { tr!("Key dibuat · public key disalin ke clipboard") });
                        ctx.changed();
                        on_saved(k);
                    }
                    Err(e) => ctx.toast(&tr!("Gagal membuat key: {}", e)),
                }
            };
            match kind.get() {
                NewKeyKind::Ed25519 => done(v.generate_key(l).map_err(|e| crate::i18n::msg(&e.to_string())), false),
                NewKeyKind::Import => {
                    let buf = text.buffer();
                    let pem = buf.text(&buf.start_iter(), &buf.end_iter(), false).to_string();
                    if pem.trim().is_empty() {
                        return ctx.toast(&tr!("Tempel private key atau pilih file dulu"));
                    }
                    let pp = pass.text().to_string();
                    done(v.import_key(l, pem, Some(pp).filter(|p| !p.is_empty())).map_err(|e| crate::i18n::msg(&e.to_string())), true);
                }
                NewKeyKind::Rsa => {
                    // ssh-keygen RSA 4096 butuh beberapa detik: jalankan di luar thread UI
                    b.set_sensitive(false);
                    spinner.set_spinning(true);
                    let (b, spinner) = (b.clone(), spinner.clone());
                    glib::spawn_future_local(async move {
                        let label2 = l.clone();
                        let pem = crate::rt::blocking(move || generate_rsa_pem(&label2)).await;
                        b.set_sensitive(true);
                        spinner.set_spinning(false);
                        done(pem.and_then(|pem| v.import_key(l, pem, None).map_err(|e| crate::i18n::msg(&e.to_string()))), false);
                    });
                }
            }
        });
    }

    let view = adw::ToolbarView::new();
    view.add_top_bar(&header);
    view.set_content(Some(&page));
    adw::NavigationPage::builder().title(tr!("SSH key baru")).tag("new-key").child(&view).build()
}

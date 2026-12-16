//! Halaman Hosts: kartu per grup, cari, dan aksi per host.

use std::cell::RefCell;
use std::collections::{BTreeMap, BTreeSet};
use std::rc::Rc;

use adw::prelude::*;
use djie_core::{AuthMethod, Host};
use gtk::gio;

use crate::ctx::{self, Ctx};
use crate::{editor, terminal, theme};

pub fn build(ctx: &Ctx) -> gtk::Widget {
    let root = gtk::Box::new(gtk::Orientation::Vertical, 0);

    // ---- Header halaman ----
    let header = gtk::Box::new(gtk::Orientation::Horizontal, 12);
    header.set_margin_top(20);
    header.set_margin_start(24);
    header.set_margin_end(24);
    header.set_margin_bottom(12);
    let titles = gtk::Box::new(gtk::Orientation::Vertical, 2);
    titles.set_hexpand(true);
    let title = gtk::Label::builder().label(tr!("Hosts")).xalign(0.0).build();
    title.add_css_class("djie-title");
    let subtitle = gtk::Label::builder().xalign(0.0).build();
    subtitle.add_css_class("djie-muted");
    titles.append(&title);
    titles.append(&subtitle);
    header.append(&titles);

    let search = gtk::SearchEntry::builder().placeholder_text(tr!("Cari host, IP, tag…")).width_chars(22).valign(gtk::Align::Center).build();
    header.append(&search);

    let hide = gtk::ToggleButton::builder().icon_name("view-reveal-symbolic").tooltip_text(tr!("Sembunyikan alamat host")).valign(gtk::Align::Center).build();
    hide.add_css_class("flat");
    header.append(&hide);

    let add = gtk::Button::builder().valign(gtk::Align::Center).build();
    add.set_child(Some(&adw::ButtonContent::builder().icon_name("list-add-symbolic").label(tr!("Host Baru")).build()));
    add.add_css_class("suggested-action");
    add.set_tooltip_text(Some(&tr!("Host Baru (Ctrl+Shift+N)")));
    let c = ctx.clone();
    add.connect_clicked(move |_| editor::open(&c, None));
    let import = gtk::Button::builder().valign(gtk::Align::Center).tooltip_text(tr!("Impor host")).build();
    import.set_child(Some(&adw::ButtonContent::builder().icon_name("document-open-symbolic").label(tr!("Impor")).build()));
    let c = ctx.clone();
    import.connect_clicked(move |_| crate::import::open(&c));
    let split = gtk::Button::builder().valign(gtk::Align::Center).icon_name("view-grid-symbolic").tooltip_text(tr!("Split & broadcast")).build();
    let c = ctx.clone();
    split.connect_clicked(move |_| split_dialog(&c));
    header.append(&split);
    header.append(&import);
    header.append(&add);
    root.append(&header);

    // ---- Isi ----
    let body = gtk::Box::new(gtk::Orientation::Vertical, 8);
    body.set_margin_start(24);
    body.set_margin_end(24);
    body.set_margin_bottom(24);
    let scroll = gtk::ScrolledWindow::builder().vexpand(true).hscrollbar_policy(gtk::PolicyType::Never).child(&body).build();
    root.append(&scroll);

    let refresh = {
        let (ctx, body, subtitle, search) = (ctx.clone(), body.clone(), subtitle.clone(), search.clone());
        move || render(&ctx, &body, &subtitle, &search.text())
    };
    let r = refresh.clone();
    search.connect_search_changed(move |_| r());
    let (r, c) = (refresh.clone(), ctx.clone());
    hide.connect_toggled(move |b| {
        c.hide_addresses.set(b.is_active());
        b.set_icon_name(if b.is_active() { "view-conceal-symbolic" } else { "view-reveal-symbolic" });
        b.set_tooltip_text(Some(&if b.is_active() { tr!("Tampilkan alamat host") } else { tr!("Sembunyikan alamat host") }));
        r();
    });
    ctx.on_change(refresh);
    root.upcast()
}

/// Cocok dengan kata cari (label, alamat, user, grup, tag). Dipakai juga menu tab baru.
pub fn matches(h: &Host, q: &str) -> bool {
    if q.is_empty() {
        return true;
    }
    let q = q.to_lowercase();
    [&h.label, &h.hostname, &h.username].iter().any(|s| s.to_lowercase().contains(&q))
        || h.group.as_deref().is_some_and(|g| g.to_lowercase().contains(&q))
        || h.tags.iter().any(|t| t.to_lowercase().contains(&q))
}

fn render(ctx: &Ctx, body: &gtk::Box, subtitle: &gtk::Label, query: &str) {
    while let Some(c) = body.first_child() {
        body.remove(&c);
    }
    let all = ctx.hosts();
    let online: usize = all.iter().filter(|h| ctx.connected_count(&h.id) > 0).count();
    subtitle.set_label(&if online > 0 {
        tr!("{} server · {} terhubung", all.len(), online)
    } else {
        tr!("{} server · klik dua kali kartu untuk connect", all.len())
    });

    if all.is_empty() {
        let status = adw::StatusPage::builder()
            .icon_name("network-server-symbolic")
            .title(tr!("Belum ada host"))
            .description(tr!("Tambahkan server pertamamu, lalu connect dengan satu klik."))
            .vexpand(true)
            .build();
        let b = gtk::Button::with_label(&tr!("Tambah host"));
        b.add_css_class("suggested-action");
        b.add_css_class("pill");
        b.set_halign(gtk::Align::Center);
        let c = ctx.clone();
        b.connect_clicked(move |_| editor::open(&c, None));
        status.set_child(Some(&b));
        body.append(&status);
        return;
    }

    let hosts: Vec<Host> = all.into_iter().filter(|h| matches(h, query)).collect();
    if hosts.is_empty() {
        let status = adw::StatusPage::builder()
            .icon_name("system-search-symbolic")
            .title(tr!("Tidak ada host yang cocok dengan “{}”", query))
            .vexpand(true)
            .build();
        body.append(&status);
        return;
    }

    // Host tanpa grup tampil paling atas dengan judul "HOSTS"
    let mut groups: BTreeMap<(u8, String), Vec<Host>> = BTreeMap::new();
    for h in hosts {
        let key = match h.group.as_deref().map(str::trim).filter(|g| !g.is_empty()) {
            Some(g) => (1, g.to_string()),
            None => (0, tr!("Hosts")),
        };
        groups.entry(key).or_default().push(h);
    }
    // Hanya grup host milik sendiri yang bisa diganti nama / dihapus (bukan "HOSTS", bukan grup tim)
    let own_groups = ctx.vault().map(|v| v.host_groups()).unwrap_or_default();
    // Buka / tutup grup: kunci "" = bagian HOSTS
    let searching = !query.trim().is_empty();
    SEARCH_COLLAPSED.with(|q| {
        let mut q = q.borrow_mut();
        if q.0 != query {
            *q = (query.to_string(), BTreeSet::new());
        }
    });
    let sections: Sections = Rc::new(RefCell::new(Vec::new()));
    for ((kind, name), list) in groups {
        let editable = kind == 1 && own_groups.contains(&name);
        let key = if kind == 1 { name.clone() } else { String::new() };
        let closed = is_collapsed(&key, searching);
        let revealer = gtk::Revealer::builder()
            .transition_type(gtk::RevealerTransitionType::SlideDown)
            .transition_duration(180)
            .reveal_child(!closed)
            .build();
        let head = group_header(ctx, &key, &name, list.len(), editable, &revealer, searching, &sections);
        body.append(&head);
        let flow = gtk::FlowBox::builder()
            .selection_mode(gtk::SelectionMode::None)
            .homogeneous(true)
            .min_children_per_line(1)
            .max_children_per_line(6)
            .row_spacing(12)
            .column_spacing(12)
            .build();
        for h in &list {
            flow.append(&card(ctx, h));
        }
        revealer.set_child(Some(&flow));
        body.append(&revealer);
    }
}

// ---- Buka / tutup grup (lokal per perangkat, tidak ikut vault / sync) ----

/// (kunci grup, revealer daftar host, chevron) dari render terakhir, untuk Expand all / Collapse all.
type Sections = Rc<RefCell<Vec<(String, gtk::Revealer, gtk::Image)>>>;

thread_local! {
    // Saat mencari semua grup berisi hasil terbuka; klik judul saat mencari hanya berlaku sampai kata cari berubah.
    static SEARCH_COLLAPSED: RefCell<(String, BTreeSet<String>)> = RefCell::new((String::new(), BTreeSet::new()));
}

fn collapsed_path() -> std::path::PathBuf {
    crate::config::data_dir().join("hostsCollapsedGroups.json")
}

fn saved_collapsed() -> BTreeSet<String> {
    std::fs::read_to_string(collapsed_path()).ok().and_then(|s| serde_json::from_str(&s).ok()).unwrap_or_default()
}

fn save_collapsed(set: &BTreeSet<String>) {
    let _ = std::fs::write(collapsed_path(), serde_json::to_string(set).unwrap_or_else(|_| "[]".into()));
}

fn is_collapsed(key: &str, searching: bool) -> bool {
    if searching {
        SEARCH_COLLAPSED.with(|q| q.borrow().1.contains(key))
    } else {
        saved_collapsed().contains(key)
    }
}

fn set_collapsed(keys: &[String], on: bool, searching: bool) {
    let apply = |set: &mut BTreeSet<String>| {
        for k in keys {
            if on { set.insert(k.clone()); } else { set.remove(k); }
        }
    };
    if searching {
        SEARCH_COLLAPSED.with(|q| apply(&mut q.borrow_mut().1));
    } else {
        let mut set = saved_collapsed();
        apply(&mut set);
        save_collapsed(&set);
    }
}

/// Grup diganti nama / digabung: status ikut nama baru. Digabung = status grup tujuan dipakai.
fn rename_collapsed(old: &str, name: &str, merged: bool) {
    let mut set = saved_collapsed();
    if set.remove(old) {
        if !merged {
            set.insert(name.to_string());
        }
        save_collapsed(&set);
    }
}

fn forget_collapsed(name: &str) {
    let mut set = saved_collapsed();
    if set.remove(name) {
        save_collapsed(&set);
    }
}

fn show_section(revealer: &gtk::Revealer, chevron: &gtk::Image, open: bool) {
    revealer.set_reveal_child(open);
    if open { chevron.remove_css_class("collapsed") } else { chevron.add_css_class("collapsed") }
}

fn auth_label(a: AuthMethod) -> &'static str {
    match a {
        AuthMethod::Password => "Password",
        AuthMethod::Key => "SSH Key",
        AuthMethod::Agent => "Agent",
    }
}

fn card(ctx: &Ctx, h: &Host) -> gtk::Widget {
    let card = gtk::Box::new(gtk::Orientation::Vertical, 12);
    card.add_css_class("djie-card");
    theme::tint_card(&card, &h.color);
    card.set_width_request(250);

    let top = gtk::Box::new(gtk::Orientation::Horizontal, 12);
    top.append(&theme::color_tile(&h.color, "network-server-symbolic", 40));
    let names = gtk::Box::new(gtk::Orientation::Vertical, 2);
    names.set_hexpand(true);
    names.set_valign(gtk::Align::Center);
    let t = gtk::Label::builder().label(ctx::host_title(h)).xalign(0.0).ellipsize(gtk::pango::EllipsizeMode::End).build();
    t.add_css_class("djie-card-title");
    let a = gtk::Label::builder().label(ctx::host_address(h, ctx.hide_addresses.get())).xalign(0.0).ellipsize(gtk::pango::EllipsizeMode::End).build();
    a.add_css_class("djie-card-addr");
    names.append(&t);
    names.append(&a);
    top.append(&names);
    let menu = menu_button(ctx, h);
    top.append(&menu);
    card.append(&top);
    // Klik kanan kartu = menu yang sama dengan tombol "…"
    let right = gtk::GestureClick::builder().button(3).build();
    right.connect_pressed(move |g, _, _, _| {
        g.set_state(gtk::EventSequenceState::Claimed);
        menu.popup();
    });
    card.add_controller(right);

    let bottom = gtk::Box::new(gtk::Orientation::Horizontal, 6);
    let chip = gtk::Label::new(Some(auth_label(h.auth)));
    chip.add_css_class("djie-chip");
    if ctx.is_team_host(&h.id) {
        let t = gtk::Label::new(Some(&tr!("Tim")));
        t.add_css_class("djie-chip");
        t.add_css_class("team");
        t.set_valign(gtk::Align::Center);
        t.set_tooltip_text(Some(&tr!("Host tim · hanya admin yang bisa mengubah")));
        bottom.append(&t);
    }
    chip.set_valign(gtk::Align::Center);
    bottom.append(&chip);
    for tag in h.tags.iter().filter(|t| !t.is_empty()).take(2) {
        let c = gtk::Label::new(Some(tag));
        c.add_css_class("djie-chip");
        c.set_valign(gtk::Align::Center);
        bottom.append(&c);
    }
    let n = ctx.connected_count(&h.id);
    if n > 0 {
        let c = gtk::Label::new(Some(if n > 1 { tr!("Terhubung ×{}", n) } else { tr!("Terhubung") }.as_str()));
        c.add_css_class("djie-chip");
        c.add_css_class("online");
        c.set_valign(gtk::Align::Center);
        bottom.append(&c);
    }
    let spacer = gtk::Box::new(gtk::Orientation::Horizontal, 0);
    spacer.set_hexpand(true);
    bottom.append(&spacer);
    let connect = gtk::Button::builder().tooltip_text(tr!("Connect (klik dua kali kartu)")).build();
    connect.set_child(Some(&adw::ButtonContent::builder().icon_name("media-playback-start-symbolic").label(tr!("Connect")).build()));
    connect.add_css_class("suggested-action");
    connect.add_css_class("pill");
    connect.add_css_class("small");
    let (c, host) = (ctx.clone(), h.clone());
    connect.connect_clicked(move |_| terminal::open_host(&c, &host, None));
    bottom.append(&connect);
    card.append(&bottom);

    let dbl = gtk::GestureClick::new();
    let (c, host) = (ctx.clone(), h.clone());
    dbl.connect_pressed(move |g, n, _, _| {
        if n == 2 {
            g.set_state(gtk::EventSequenceState::Claimed);
            terminal::open_host(&c, &host, None);
        }
    });
    card.add_controller(dbl);
    card.upcast()
}

fn menu_button(ctx: &Ctx, h: &Host) -> gtk::MenuButton {
    let group = gio::SimpleActionGroup::new();
    let add = |name: &str, f: Box<dyn Fn()>| {
        let a = gio::SimpleAction::new(name, None);
        a.connect_activate(move |_, _| f());
        group.add_action(&a);
    };
    let (c, host) = (ctx.clone(), h.clone());
    add("connect", Box::new(move || terminal::open_host(&c, &host, None)));
    let (c, host) = (ctx.clone(), h.clone());
    add("edit", Box::new(move || {
        if c.is_team_host(&host.id) {
            return c.toast(&tr!("Host tim · hanya admin yang bisa mengubah"));
        }
        editor::open(&c, Some(host.clone()))
    }));
    let (c, host) = (ctx.clone(), h.clone());
    add("info", Box::new(move || crate::server_info::open(&c, &host)));
    let (c, host) = (ctx.clone(), h.clone());
    add("admin", Box::new(move || crate::admin::open(&c, &host)));
    let (c, host) = (ctx.clone(), h.clone());
    add("docker", Box::new(move || crate::docker::open_for(&c, &host)));
    let (c, host) = (ctx.clone(), h.clone());
    add("sftp", Box::new(move || crate::sftp::open(&c, &host)));
    let (c, host) = (ctx.clone(), h.clone());
    add("duplicate", Box::new(move || {
        let mut copy = host.clone();
        copy.id = String::new();
        copy.label = tr!("{} (salinan)", ctx::host_title(&host));
        if let Some(v) = c.vault() {
            match v.upsert_host(copy) {
                Ok(_) => c.changed(),
                Err(e) => c.error(e),
            }
        }
    }));
    let (c, host) = (ctx.clone(), h.clone());
    add("copy", Box::new(move || {
        ctx::copy_text(&ctx::host_address(&host, false));
        c.toast(&tr!("Alamat disalin"));
    }));
    let (c, host) = (ctx.clone(), h.clone());
    add("delete", Box::new(move || {
        if c.is_team_host(&host.id) {
            return c.toast(&tr!("Host tim · hanya admin yang bisa mengubah"));
        }
        confirm_delete(&c, &host)
    }));

    let own = !ctx.is_team_host(&h.id);
    let current = h.group.as_deref().map(str::trim).unwrap_or("").to_string();
    // Pindah ke grup: target = nama grup, "" = tanpa grup. Stateful supaya grup sekarang bertanda.
    let mv = gio::SimpleAction::new_stateful("move", Some(gtk::glib::VariantTy::STRING), &current.to_variant());
    let (c, id) = (ctx.clone(), h.id.clone());
    mv.connect_activate(move |_, p| {
        let g = p.and_then(|p| p.get::<String>()).unwrap_or_default();
        move_to_group(&c, &id, Some(g));
    });
    group.add_action(&mv);
    let (c, id) = (ctx.clone(), h.id.clone());
    add("move-new", Box::new(move || {
        let (c2, id) = (c.clone(), id.clone());
        ask_group_name(&c, &tr!("Grup baru"), "", &tr!("Pindahkan"), move |name| move_to_group(&c2, &id, Some(name)));
    }));

    let menu = gio::Menu::new();
    let s1 = gio::Menu::new();
    s1.append(Some(&tr!("Connect")), Some("host.connect"));
    s1.append(Some(&tr!("Buka SFTP")), Some("host.sftp"));
    s1.append(Some(&tr!("Info server")), Some("host.info"));
    s1.append(Some(&tr!("Kelola Server")), Some("host.admin"));
    s1.append(Some("Docker"), Some("host.docker"));
    s1.append(Some(&tr!("Edit")), Some("host.edit"));
    s1.append(Some(&tr!("Duplikat")), Some("host.duplicate"));
    s1.append(Some(&tr!("Salin alamat")), Some("host.copy"));
    menu.append_section(None, &s1);
    if own {
        let groups = ctx.vault().map(|v| v.host_groups()).unwrap_or_default();
        let sub = gio::Menu::new();
        let list = gio::Menu::new();
        for g in &groups {
            let item = gio::MenuItem::new(Some(g), None);
            item.set_action_and_target_value(Some("host.move"), Some(&g.to_variant()));
            list.append_item(&item);
        }
        sub.append_section(None, &list);
        let extra = gio::Menu::new();
        extra.append(Some(&tr!("Grup baru…")), Some("host.move-new"));
        let none = gio::MenuItem::new(Some(&tr!("Tanpa grup")), None);
        none.set_action_and_target_value(Some("host.move"), Some(&"".to_variant()));
        extra.append_item(&none);
        sub.append_section(None, &extra);
        let s = gio::Menu::new();
        s.append_submenu(Some(&tr!("Pindah ke grup")), &sub);
        menu.append_section(None, &s);
    }
    let s2 = gio::Menu::new();
    s2.append(Some(&tr!("Hapus")), Some("host.delete"));
    menu.append_section(None, &s2);

    let b = gtk::MenuButton::builder().icon_name("view-more-symbolic").menu_model(&menu).valign(gtk::Align::Start).build();
    b.add_css_class("flat");
    b.add_css_class("circular");
    b.insert_action_group("host", Some(&group));
    b
}

// ---- Grup ----

/// Judul grup + jumlah host. Klik untuk menutup / membuka daftar host (chevron di kiri). Tombol "…"
/// (muncul saat kursor di atasnya) dan menu klik kanan berisi Expand all / Collapse all, plus ganti nama /
/// hapus untuk grup milik sendiri.
#[allow(clippy::too_many_arguments)]
fn group_header(ctx: &Ctx, key: &str, name: &str, count: usize, editable: bool, revealer: &gtk::Revealer, searching: bool, sections: &Sections) -> gtk::Widget {
    let head = gtk::Box::new(gtk::Orientation::Horizontal, 4);
    head.add_css_class("djie-group-head");
    let chevron = gtk::Image::from_icon_name("pan-down-symbolic");
    chevron.add_css_class("djie-group-chevron");
    if !revealer.reveals_child() {
        chevron.add_css_class("collapsed");
    }
    chevron.set_valign(gtk::Align::End);
    head.append(&chevron);
    let label = gtk::Label::builder().label(format!("{}  ·  {}", name.to_uppercase(), count)).xalign(0.0).build();
    label.add_css_class("djie-group");
    head.append(&label);
    sections.borrow_mut().push((key.to_string(), revealer.clone(), chevron.clone()));

    let actions = gio::SimpleActionGroup::new();
    for (action, open) in [("expand-all", true), ("collapse-all", false)] {
        let a = gio::SimpleAction::new(action, None);
        let s = sections.clone();
        a.connect_activate(move |_, _| {
            let list = s.borrow();
            let keys: Vec<String> = list.iter().map(|(k, _, _)| k.clone()).collect();
            set_collapsed(&keys, !open, searching);
            for (_, r, c) in list.iter() {
                show_section(r, c, open);
            }
        });
        actions.add_action(&a);
    }
    let menu = gio::Menu::new();
    let s0 = gio::Menu::new();
    s0.append(Some(&tr!("Buka semua grup")), Some("group.expand-all"));
    s0.append(Some(&tr!("Tutup semua grup")), Some("group.collapse-all"));
    menu.append_section(None, &s0);
    if editable {
        let rename = gio::SimpleAction::new("rename", None);
        let (c, n) = (ctx.clone(), name.to_string());
        rename.connect_activate(move |_, _| rename_group(&c, n.clone()));
        actions.add_action(&rename);
        let delete = gio::SimpleAction::new("delete", None);
        let (c, n) = (ctx.clone(), name.to_string());
        delete.connect_activate(move |_, _| delete_group(&c, n.clone()));
        actions.add_action(&delete);
        let s1 = gio::Menu::new();
        s1.append(Some(&tr!("Ganti nama grup…")), Some("group.rename"));
        menu.append_section(None, &s1);
        let s2 = gio::Menu::new();
        s2.append(Some(&tr!("Hapus grup…")), Some("group.delete"));
        menu.append_section(None, &s2);
    }
    head.insert_action_group("group", Some(&actions));

    let b = gtk::MenuButton::builder().icon_name("view-more-symbolic").menu_model(&menu).valign(gtk::Align::End).tooltip_text(tr!("Opsi grup")).build();
    b.add_css_class("flat");
    b.add_css_class("djie-group-menu");
    b.set_opacity(0.0);
    head.append(&b);

    let motion = gtk::EventControllerMotion::new();
    let bb = b.clone();
    motion.connect_enter(move |_, _, _| bb.set_opacity(1.0));
    let bb = b.clone();
    motion.connect_leave(move |_| if !bb.is_active() { bb.set_opacity(0.0) });
    head.add_controller(motion);
    b.connect_active_notify(|b| if !b.is_active() { b.set_opacity(0.0) });

    // Klik kiri judul = buka / tutup, kecuali klik di tombol "…"
    let click = gtk::GestureClick::builder().button(1).build();
    let (k, r, c, h, bb) = (key.to_string(), revealer.clone(), chevron.clone(), head.clone(), b.clone());
    click.connect_released(move |_, _, x, y| {
        if h.pick(x, y, gtk::PickFlags::DEFAULT).is_some_and(|w| w == *bb.upcast_ref::<gtk::Widget>() || w.is_ancestor(&bb)) {
            return;
        }
        let open = !r.reveals_child();
        set_collapsed(std::slice::from_ref(&k), !open, searching);
        show_section(&r, &c, open);
    });
    head.add_controller(click);
    head.set_tooltip_text(Some(&tr!("Klik untuk membuka / menutup")));
    head.set_cursor_from_name(Some("pointer"));

    let right = gtk::GestureClick::builder().button(3).build();
    right.connect_pressed(move |g, _, _, _| {
        g.set_state(gtk::EventSequenceState::Claimed);
        b.set_opacity(1.0);
        b.popup();
    });
    head.add_controller(right);
    head.upcast()
}

/// Minta nama grup (tombol OK mati selama nama kosong). `on_ok` menerima nama tanpa spasi di awal/akhir.
fn ask_group_name(ctx: &Ctx, title: &str, initial: &str, ok: &str, on_ok: impl Fn(String) + 'static) {
    let d = adw::AlertDialog::new(Some(title), None);
    let e = gtk::Entry::builder().text(initial).placeholder_text(tr!("Nama grup")).activates_default(true).build();
    d.set_extra_child(Some(&e));
    d.add_responses(&[("cancel", &tr!("Batal")), ("ok", ok)]);
    d.set_response_appearance("ok", adw::ResponseAppearance::Suggested);
    d.set_default_response(Some("ok"));
    d.set_close_response("cancel");
    d.set_response_enabled("ok", !initial.trim().is_empty());
    let dw = d.downgrade();
    e.connect_changed(move |e| {
        if let Some(d) = dw.upgrade() {
            d.set_response_enabled("ok", !e.text().trim().is_empty());
        }
    });
    let entry = e.clone();
    d.connect_response(None, move |_, r| {
        let name = entry.text().trim().to_string();
        if r == "ok" && !name.is_empty() {
            on_ok(name);
        }
    });
    d.present(Some(&ctx.window));
    e.grab_focus();
}

/// Ganti nama grup. Kalau nama sudah dipakai grup lain, tanya dulu apakah mau digabung.
fn rename_group(ctx: &Ctx, old: String) {
    let (c, initial) = (ctx.clone(), old.clone());
    ask_group_name(ctx, &tr!("Ganti nama grup"), &initial, &tr!("Ganti nama"), move |name| {
        if name == old {
            return;
        }
        let groups = c.vault().map(|v| v.host_groups()).unwrap_or_default();
        let other = groups.iter().filter(|g| **g != old).find(|g| **g == name)
            .or_else(|| groups.iter().filter(|g| **g != old).find(|g| g.to_lowercase() == name.to_lowercase()))
            .cloned();
        let Some(other) = other else {
            if apply_rename(&c, &old, &name, false) {
                c.toast(&tr!("Grup diganti nama menjadi “{}”", name));
            }
            return;
        };
        let n = own_count(&c, &old);
        let (c2, old2) = (c.clone(), old.clone());
        // Dialog berikutnya setelah dialog nama tertutup
        gtk::glib::idle_add_local_once(move || {
            let d = adw::AlertDialog::new(
                Some(&tr!("Gabungkan ke grup “{}”?", other)),
                Some(&tr!("Grup “{}” sudah ada. {} host dari “{}” akan dipindah ke sana.", other, n, old2)),
            );
            d.add_responses(&[("cancel", &tr!("Batal")), ("merge", &tr!("Gabungkan"))]);
            d.set_response_appearance("merge", adw::ResponseAppearance::Suggested);
            d.set_default_response(Some("cancel"));
            let c3 = c2.clone();
            d.connect_response(None, move |_, r| {
                if r == "merge" && apply_rename(&c3, &old2, &other, true) {
                    c3.toast(&tr!("Grup “{}” digabung ke “{}”", old2, other));
                }
            });
            d.present(Some(&c2.window));
        });
    });
}

fn apply_rename(ctx: &Ctx, old: &str, name: &str, merged: bool) -> bool {
    let Some(v) = ctx.vault() else { return false };
    match v.rename_group(old.to_string(), name.to_string()) {
        Ok(_) => {
            rename_collapsed(old, name, merged);
            ctx.changed();
            true
        }
        Err(e) => {
            ctx.error(e);
            false
        }
    }
}

/// Hapus grup: host tidak ikut terhapus, hanya pindah ke bagian tanpa grup.
fn delete_group(ctx: &Ctx, name: String) {
    let n = own_count(ctx, &name);
    let d = adw::AlertDialog::new(
        Some(&tr!("Hapus grup “{}”?", name)),
        Some(&tr!("{} host akan dipindah ke HOSTS (tanpa grup). Host tidak ikut terhapus.", n)),
    );
    d.add_responses(&[("cancel", &tr!("Batal")), ("delete", &tr!("Hapus grup"))]);
    d.set_response_appearance("delete", adw::ResponseAppearance::Destructive);
    d.set_default_response(Some("cancel"));
    let c = ctx.clone();
    d.connect_response(None, move |_, r| {
        if r == "delete"
            && let Some(v) = c.vault() {
                match v.delete_group(name.clone()) {
                    Ok(_) => {
                        forget_collapsed(&name);
                        c.toast(&tr!("Grup “{}” dihapus", name));
                        c.changed();
                    }
                    Err(e) => c.error(e),
                }
            }
    });
    d.present(Some(&ctx.window));
}

fn own_count(ctx: &Ctx, group: &str) -> usize {
    ctx.vault()
        .map(|v| v.hosts().iter().filter(|h| h.group.as_deref().map(str::trim) == Some(group)).count())
        .unwrap_or(0)
}

/// `Some("")` / `None` = tanpa grup.
fn move_to_group(ctx: &Ctx, id: &str, group: Option<String>) {
    let Some(v) = ctx.vault() else { return };
    let group = group.filter(|g| !g.trim().is_empty());
    match v.move_hosts_to_group(vec![id.to_string()], group) {
        Ok(_) => ctx.changed(),
        Err(e) => ctx.error(e),
    }
}

pub fn confirm_delete(ctx: &Ctx, h: &Host) {
    let d = adw::AlertDialog::new(
        Some(&tr!("Hapus host “{}”?", ctx::host_title(h))),
        Some(&tr!("Tindakan ini tidak bisa dibatalkan.")),
    );
    d.add_responses(&[("cancel", &tr!("Batal")), ("delete", &tr!("Hapus"))]);
    d.set_response_appearance("delete", adw::ResponseAppearance::Destructive);
    d.set_default_response(Some("cancel"));
    let (c, id) = (ctx.clone(), h.id.clone());
    d.connect_response(None, move |_, r| {
        if r == "delete"
            && let Some(v) = c.vault() {
                match v.delete_host(id.clone()) {
                    Ok(()) => {
                        c.toast(&tr!("Host dihapus"));
                        c.changed();
                    }
                    Err(e) => c.error(e),
                }
            }
    });
    d.present(Some(&ctx.window));
}


/// Pilih 2–4 server untuk dibuka berdampingan (split & broadcast).
pub fn split_dialog(ctx: &Ctx) {
    let hosts = ctx.hosts();
    if hosts.len() < 2 {
        return ctx.toast(&tr!("Tambahkan host dulu"));
    }
    let d = adw::AlertDialog::new(Some(&tr!("Split & broadcast")), Some(&tr!("Buka berdampingan, ketikan dikirim ke semua")));
    let list = gtk::ListBox::new();
    list.add_css_class("boxed-list");
    list.set_selection_mode(gtk::SelectionMode::None);
    let picked: std::rc::Rc<std::cell::RefCell<Vec<String>>> = Default::default();
    let checks: std::rc::Rc<std::cell::RefCell<Vec<gtk::CheckButton>>> = Default::default();
    for h in &hosts {
        let c = gtk::CheckButton::new();
        let row = adw::ActionRow::builder()
            .title(gtk::glib::markup_escape_text(&ctx::host_title(h)))
            .subtitle(gtk::glib::markup_escape_text(&ctx::host_address(h, ctx.hide_addresses.get())))
            .activatable_widget(&c)
            .build();
        row.add_prefix(&c);
        let (p, id, cs, c2) = (picked.clone(), h.id.clone(), checks.clone(), c.clone());
        c.connect_toggled(move |b| {
            let mut v = p.borrow_mut();
            v.retain(|x| x != &id);
            if b.is_active() {
                v.push(id.clone());
            }
            // Maksimal 4: kunci kotak lain
            let full = v.len() >= 4;
            for o in cs.borrow().iter().filter(|o| **o != c2) {
                o.set_sensitive(!full || o.is_active());
            }
        });
        checks.borrow_mut().push(c);
        list.append(&row);
    }
    let b = gtk::Box::new(gtk::Orientation::Vertical, 6);
    b.append(&gtk::ScrolledWindow::builder().child(&list).propagate_natural_height(true).max_content_height(360).min_content_width(340).build());
    let hint = gtk::Label::new(Some(&tr!("Maksimal {} server dalam satu split", 4)));
    hint.add_css_class("djie-hint");
    b.append(&hint);
    d.set_extra_child(Some(&b));
    d.add_responses(&[("cancel", &tr!("Batal")), ("open", &tr!("Split & broadcast"))]);
    d.set_response_appearance("open", adw::ResponseAppearance::Suggested);
    let c = ctx.clone();
    d.connect_response(None, move |_, r| {
        if r != "open" {
            return;
        }
        let ids = picked.borrow().clone();
        let chosen: Vec<Host> = ids.iter().filter_map(|id| hosts.iter().find(|h| &h.id == id).cloned()).collect();
        if chosen.len() < 2 {
            return c.toast(&tr!("Pilih 2–4 server"));
        }
        crate::terminal::open_split(&c, chosen);
    });
    d.present(Some(&ctx.window));
}

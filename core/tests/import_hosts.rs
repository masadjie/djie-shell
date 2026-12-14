//! Impor host ke vault: key dari disk masuk Keychain sekali, host ganda dilewati, jump host tersambung.

use djie_core::{import_parse, AuthMethod, Vault};

#[test]
fn import_into_vault() {
    let dir = std::env::temp_dir().join(format!("djie-import-{}", std::process::id()));
    std::fs::create_dir_all(&dir).unwrap();
    let vault_path = dir.join("vault.djie");
    let _ = std::fs::remove_file(&vault_path);
    let v = Vault::create(vault_path.to_string_lossy().into(), "password-tes-123".into()).unwrap();

    // Private key OpenSSH asli dari generator Keychain
    let key = v.generate_key("sumber".into()).unwrap();
    let key_file = dir.join("id_tes");
    std::fs::write(&key_file, &key.private_key).unwrap();
    v.delete_key(key.id.clone()).unwrap();

    let cfg = format!(
        "Host bastion\n  HostName 203.0.113.1\n  User ops\n  IdentityFile {k}\n\nHost app\n  HostName 10.0.0.5\n  User deploy\n  IdentityFile {k}\n  ProxyJump bastion\n\nHost lama\n  HostName 10.0.0.9\n  User root\n\nHost hilang\n  HostName 10.0.0.10\n  IdentityFile {missing}\n  ProxyJump entah\n",
        k = key_file.display(),
        missing = dir.join("tidak-ada").display()
    );
    let scan = import_parse(cfg.into_bytes(), "config".into()).unwrap();
    assert_eq!(scan.hosts.len(), 4);

    // Host "lama" sudah ada di vault
    let existing = djie_core::Host {
        id: String::new(),
        hostname: "10.0.0.9".into(),
        label: "lama".into(),
        group: None,
        tags: vec![],
        color: "#3FD0B4".into(),
        port: 22,
        username: "root".into(),
        auth: AuthMethod::Password,
        password: None,
        key_id: None,
        agent_forwarding: false,
        startup_snippet: None,
        jump_host_id: None,
        proxy: None,
        env: vec![],
        charset: "UTF-8".into(),
        terminal_theme: None,
        credential_id: None,
        updated_at: 0,
        deleted: false,
    };
    v.upsert_host(existing).unwrap();

    let checked = v.import_check(scan.hosts);
    assert_eq!(checked.iter().filter(|h| h.exists).count(), 1);

    let report = v.import_hosts(checked.clone()).unwrap();
    assert_eq!((report.added, report.skipped, report.keys_added), (3, 1, 1));
    assert_eq!(report.warnings.len(), 2, "{:?}", report.warnings);

    let hosts = v.hosts();
    let by = |l: &str| hosts.iter().find(|h| h.label == l).unwrap().clone();
    let (bastion, app, hilang) = (by("bastion"), by("app"), by("hilang"));
    assert_eq!(bastion.auth, AuthMethod::Key);
    assert_eq!(app.key_id, bastion.key_id, "satu file key = satu entri Keychain");
    assert_eq!(app.jump_host_id.as_deref(), Some(bastion.id.as_str()));
    assert_eq!(hilang.auth, AuthMethod::Password);
    assert_eq!(v.keys().len(), 1);

    // Impor kedua kali: semua sudah ada
    let again = v.import_hosts(checked).unwrap();
    assert_eq!((again.added, again.skipped), (0, 4));

    std::fs::remove_dir_all(&dir).ok();
}

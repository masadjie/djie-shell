//! Skrip multi-query & saran kolom di SQLite (tanpa server).

use djie_core::{DbConnection, DbEngine, DbSession};

#[tokio::test]
async fn multi_statement_script_and_columns() {
    let path = std::env::temp_dir().join(format!("djie_script_{}.db", std::process::id()));
    let _ = std::fs::remove_file(&path);
    let c = DbConnection {
        id: String::new(), label: "tes".into(), engine: DbEngine::Sqlite, host: String::new(), port: 0,
        username: String::new(), password: None, database: String::new(), file_path: path.to_string_lossy().into(),
        tls: false, ssh_host_id: None, color: String::new(), updated_at: 0, deleted: false,
    };
    let s = DbSession::connect(c, None).await.expect("connect");
    s.run_script(None, "CREATE TABLE d_cc_group_cash_movement (id INTEGER, amount INTEGER);\nCREATE TABLE d_cc_group_cash_pos (id INTEGER, pos_name TEXT)".into())
        .await
        .expect("create");

    let r = s
        .run_script(
            None,
            "insert into d_cc_group_cash_movement (id, amount) values (1, 10), (2, 20)\n\
             update d_cc_group_cash_movement set amount = 30 where id = 2\n\
             insert into d_cc_group_cash_pos (id, pos_name) values (1, 'a;b')\n\
             delete from d_cc_group_cash_movement where id = 1\n\
             select * from d_cc_group_cash_movement\n\
             select * from d_cc_group_cash_pos"
                .into(),
        )
        .await
        .expect("script");
    assert_eq!(r.error, None);
    let affected: Vec<Option<u64>> = r.results.iter().map(|x| x.result.affected).collect();
    assert_eq!(affected, vec![Some(2), Some(1), Some(1), Some(1), None, None]);
    assert_eq!(r.results[4].result.rows, vec![vec![Some("2".into()), Some("30".into())]]);
    assert_eq!(r.results[5].result.columns, vec!["id", "pos_name"]);
    assert_eq!(r.results[5].result.rows[0][1], Some("a;b".into()));
    assert_eq!(r.results[5].sql, "select * from d_cc_group_cash_pos");

    // Error di statement ke-2: hasil statement pertama tetap ada
    let r = s.run_script(None, "select 1\nselect * from tidak_ada".into()).await.expect("partial");
    assert_eq!(r.results.len(), 1);
    assert_eq!(r.error_index, Some(2));
    assert!(r.error.is_some());
    // Error di statement pertama: Err
    assert!(s.run_script(None, "select * from tidak_ada".into()).await.is_err());

    // Saran kolom setelah WHERE dan setelah alias.
    let sql = "select * from d_cc_group_cash_movement m join d_cc_group_cash_pos p on p.id = m.id where am";
    let hits = s.column_suggestions(sql.into(), sql.len() as u32, "am".into(), None, 20).await;
    assert_eq!(hits.iter().map(|h| h.name.as_str()).collect::<Vec<_>>(), vec!["amount", "pos_name"]);
    let sql = "select 1\nselect * from d_cc_group_cash_movement m join d_cc_group_cash_pos p on p.";
    let hits = s.column_suggestions(sql.into(), sql.len() as u32, "".into(), None, 20).await;
    assert_eq!(hits.iter().map(|h| h.name.as_str()).collect::<Vec<_>>(), vec!["id", "pos_name"]);
    assert_eq!(hits[0].alias.as_deref(), Some("p"));

    // Folder Views & definisi view (SQLite)
    s.run_script(None, "CREATE VIEW v_pos AS SELECT pos_name FROM d_cc_group_cash_pos".into()).await.expect("view");
    let views = s.load_objects(None, djie_core::DbFolder::Views).await.expect("views");
    assert_eq!(views.iter().map(|v| v.name.as_str()).collect::<Vec<_>>(), vec!["v_pos"]);
    assert_eq!(views[0].kind, djie_core::DbObjectKind::View);
    let def = s.object_definition(None, views[0].clone()).await.expect("definisi");
    assert!(def.starts_with("CREATE VIEW v_pos"));
    assert_eq!(s.object_folders(), vec![djie_core::DbFolder::Tables, djie_core::DbFolder::Views]);
    let _ = std::fs::remove_file(&path);
}

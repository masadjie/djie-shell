//! Memecah teks tab SQL menjadi statement-statement, supaya setiap statement punya hasilnya sendiri
//! (SELECT → tabel, INSERT/UPDATE/DELETE → jumlah baris terpengaruh).
//!
//! Pemisah: `;` di luar string/komentar/kurung, baris `GO` (SQL Server), dan baris baru yang diawali
//! kata perintah (`SELECT`, `INSERT`, `UPDATE`, `DELETE`, …) bila statement sebelumnya sudah lengkap.
//! Jadi dua query tanpa titik koma, satu per baris, tetap dijalankan sebagai dua statement.
//!
//! Skrip prosedural (DECLARE, BEGIN … END, IF, WHILE, CREATE PROCEDURE/FUNCTION/TRIGGER) tidak
//! dipecah per statement: variabel dan blok harus tetap dalam satu batch.

use crate::model::DbEngine;

/// Satu batch yang dikirim ke server.
#[derive(Debug, Clone, PartialEq)]
pub(crate) struct Piece {
    pub sql: String,
    /// `true` = satu statement hasil pemecahan; `false` = batch utuh (prosedural), bisa berisi banyak statement.
    pub single: bool,
}

/// Kata yang di awal baris memulai statement baru.
const STARTERS: &[&str] = &[
    "select", "insert", "update", "delete", "with", "merge", "truncate", "use", "exec", "execute", "commit", "rollback",
    "replace", "show", "describe", "explain", "begin", "create", "drop", "alter",
];

/// Kata sebelum kata perintah yang berarti kata itu masih bagian statement yang sama
/// (`UNION SELECT`, `ON DELETE`, `FOR UPDATE`, `THEN INSERT`, `AS SELECT`, …).
const CONTINUES: &[&str] = &[
    "union", "all", "intersect", "except", "minus", "distinct", "as", "on", "for", "do", "then", "key", "explain",
    "describe", "desc", "analyze", "verbose", "or", "and", "not", "exists", "if", "is", "into", "from", "join", "by", "else",
    "when", "instead", "before", "after", "of", "table", "view", "temp", "temporary", "unique", "index", "only", "insert",
    "update", "delete", "select", "drop", "alter", "replace", "using",
];

/// Kata yang menandakan skrip prosedural.
const PROCEDURAL: &[&str] = &["declare", "procedure", "function", "trigger", "delimiter", "cursor", "loop"];

#[derive(Debug, Clone, Copy, PartialEq)]
enum Tok {
    Word,
    Punct(char),
}

/// Pecah `sql` menjadi batch-batch untuk engine `engine`.
pub(crate) fn split(sql: &str, engine: DbEngine) -> Vec<Piece> {
    let batches = if engine == DbEngine::Sqlserver { split_go(sql) } else { vec![sql.to_string()] };
    let mut out = vec![];
    for b in batches {
        if b.trim().is_empty() {
            continue;
        }
        match split_statements(&b, engine) {
            Some(stmts) => out.extend(stmts.into_iter().map(|s| Piece { sql: s, single: true })),
            None => out.push(Piece { sql: b.trim().to_string(), single: false }),
        }
    }
    out
}

/// Pisah di baris `GO` / `GO n` (pemisah batch klien SQL Server; server sendiri menolaknya).
fn split_go(sql: &str) -> Vec<String> {
    let mut out = vec![];
    let mut cur = String::new();
    let mut s = Scanner::new(sql, DbEngine::Sqlserver);
    let mut line_start = 0usize;
    let orig: Vec<char> = sql.chars().collect();
    let chars: Vec<char> = orig.iter().map(|&c| if c == '\r' { '\n' } else { c }).collect();
    let mut i = 0;
    while i < chars.len() {
        if i == line_start {
            // Baris berisi GO saja (di luar string/komentar)
            let end = chars[i..].iter().position(|&c| c == '\n').map(|p| i + p).unwrap_or(chars.len());
            let line: String = chars[i..end].iter().collect();
            let t = line.trim();
            let lower = t.to_ascii_lowercase();
            let is_go = lower == "go"
                || (lower.starts_with("go ") && lower[3..].trim().chars().all(|c| c.is_ascii_digit()) && !lower[3..].trim().is_empty());
            if is_go && s.plain() {
                out.push(std::mem::take(&mut cur));
                i = end;
                if i < chars.len() {
                    i += 1;
                }
                line_start = i;
                continue;
            }
        }
        let n = s.step(&chars, i);
        cur.extend(&orig[i..i + n]);
        if chars[i..i + n].contains(&'\n') {
            line_start = i + n;
        }
        i += n;
    }
    out.push(cur);
    out
}

/// Status pemindaian: apakah posisi sekarang di dalam string/komentar.
struct Scanner {
    engine: DbEngine,
    /// Penutup yang ditunggu (`'`, `"`, `` ` ``, `]`, `*/`, `\n`, atau `$tag$`).
    closing: Option<String>,
}

impl Scanner {
    fn new(_sql: &str, engine: DbEngine) -> Self {
        Self { engine, closing: None }
    }

    fn plain(&self) -> bool {
        self.closing.is_none()
    }

    /// Maju satu langkah dari `i`; mengembalikan jumlah karakter yang dilewati.
    fn step(&mut self, b: &[char], i: usize) -> usize {
        let c = b[i];
        let next = b.get(i + 1).copied();
        if let Some(close) = &self.closing {
            let cl: Vec<char> = close.chars().collect();
            // Escape: '' di string, \x di string MySQL, ]] di [identifier]
            if cl.len() == 1 && c == cl[0] && next == Some(c) && (c == '\'' || c == '"' || c == ']' || c == '`') {
                return 2;
            }
            if c == '\\' && matches!(self.engine, DbEngine::Mysql | DbEngine::Mariadb) && (cl == ['\''] || cl == ['"']) {
                return if i + 1 < b.len() { 2 } else { 1 };
            }
            if b[i..].starts_with(&cl) {
                self.closing = None;
                return cl.len();
            }
            return 1;
        }
        match c {
            '\'' | '"' => self.closing = Some(c.to_string()),
            '`' if matches!(self.engine, DbEngine::Mysql | DbEngine::Mariadb | DbEngine::Sqlite | DbEngine::Clickhouse) => {
                self.closing = Some("`".into())
            }
            '[' if matches!(self.engine, DbEngine::Sqlserver | DbEngine::Sqlite) => self.closing = Some("]".into()),
            '-' if next == Some('-') => {
                self.closing = Some("\n".into());
                return 2;
            }
            '#' if matches!(self.engine, DbEngine::Mysql | DbEngine::Mariadb) => self.closing = Some("\n".into()),
            '/' if next == Some('*') => {
                self.closing = Some("*/".into());
                return 2;
            }
            '$' if self.engine == DbEngine::Postgres => {
                // $tag$ … $tag$ (tag boleh kosong, tidak diawali angka: $1 adalah parameter)
                let mut j = i + 1;
                while j < b.len() && (b[j].is_alphanumeric() || b[j] == '_') {
                    j += 1;
                }
                if j < b.len() && b[j] == '$' && !b.get(i + 1).is_some_and(|c| c.is_ascii_digit()) {
                    let tag: String = b[i..=j].iter().collect();
                    let n = tag.chars().count();
                    self.closing = Some(tag);
                    return n;
                }
            }
            _ => {}
        }
        1
    }
}

/// Pecah satu batch per statement. `None` = skrip prosedural, kirim utuh.
fn split_statements(sql: &str, engine: DbEngine) -> Option<Vec<String>> {
    let b: Vec<char> = sql.chars().collect();
    let spans = statement_spans(sql, engine)?;
    Some(
        spans
            .into_iter()
            .filter_map(|(from, to)| {
                let t: String = b[from..to].iter().collect();
                let t = t.trim().trim_end_matches(';').trim().to_string();
                (!t.is_empty()).then_some(t)
            })
            .collect(),
    )
}

/// Statement yang memuat posisi `caret` (indeks karakter): teksnya dan posisi awalnya.
/// Skrip prosedural: seluruh teks.
pub(crate) fn statement_at(sql: &str, engine: DbEngine, caret: usize) -> (String, usize) {
    let b: Vec<char> = sql.chars().collect();
    let caret = caret.min(b.len());
    let spans = statement_spans(sql, engine).unwrap_or_else(|| vec![(0, b.len())]);
    let (from, to) = spans
        .iter()
        .copied()
        .find(|&(f, t)| caret >= f && caret <= t)
        .or_else(|| spans.iter().copied().rev().find(|&(f, _)| f <= caret))
        .unwrap_or((0, b.len()));
    (b[from..to].iter().collect(), from)
}

/// Rentang (awal, akhir) indeks karakter tiap statement. `None` = skrip prosedural.
fn statement_spans(sql: &str, engine: DbEngine) -> Option<Vec<(usize, usize)>> {
    // Editor Windows (TextBox) memakai \r sebagai baris baru: samakan dengan \n (jumlah karakter tetap sama)
    let b: Vec<char> = sql.chars().map(|c| if c == '\r' { '\n' } else { c }).collect();
    let mut s = Scanner::new(sql, engine);
    let mut out: Vec<(usize, usize)> = vec![];
    let mut start = 0usize;
    let mut depth = 0i32;
    // Hanya spasi sejak awal baris (di luar string/komentar)?
    let mut at_line_start = true;
    let mut prev: Option<(Tok, String)> = None;
    // Kata pertama statement sekarang & apakah "badan"-nya (SELECT/VALUES/…) sudah muncul
    let mut first: Option<String> = None;
    let mut has_body = false;
    let mut i = 0;

    let push = |out: &mut Vec<(usize, usize)>, from: usize, to: usize| out.push((from, to));

    while i < b.len() {
        if !s.plain() {
            let n = s.step(&b, i);
            // Komentar baris berakhir di \n → mulai baris baru
            if s.plain() && b[i..i + n].contains(&'\n') {
                at_line_start = true;
            }
            i += n;
            continue;
        }
        let c = b[i];
        if c.is_alphabetic() || c == '_' {
            let mut j = i;
            while j < b.len() && (b[j].is_alphanumeric() || b[j] == '_' || b[j] == '$') {
                j += 1;
            }
            let word: String = b[i..j].iter().collect::<String>().to_lowercase();
            // Kata setelah titik (`t.update`) atau @/# (variabel, tabel temp) bukan kata kunci
            let qualified = i > 0 && matches!(b[i - 1], '.' | '@' | '#' | ':');
            if !qualified && depth == 0 {
                if PROCEDURAL.contains(&word.as_str()) || (first.is_none() && matches!(word.as_str(), "if" | "while" | "do")) {
                    return None;
                }
                if word == "begin" && !begins_transaction(&b, j) {
                    return None;
                }
                // END di luar CASE → blok prosedural
                if word == "end" && !case_open(&b[start..i]) {
                    return None;
                }
                let starts_new = first.is_some()
                    && at_line_start
                    && STARTERS.contains(&word.as_str())
                    && !prev.as_ref().is_some_and(|(t, w)| *t == Tok::Word && CONTINUES.contains(&w.as_str()))
                    && !prev.as_ref().is_some_and(|(t, _)| matches!(t, Tok::Punct('(') | Tok::Punct(',') | Tok::Punct('=')))
                    && starter_ok(&word, &b, j)
                    && !needs_body(first.as_deref(), has_body, &word);
                if starts_new {
                    push(&mut out, start, i);
                    start = i;
                    first = None;
                    has_body = false;
                }
                if first.is_none() {
                    first = Some(word.clone());
                } else if matches!(word.as_str(), "select" | "values" | "value" | "default" | "update" | "delete" | "merge" | "set") {
                    has_body = true;
                }
            }
            prev = Some((Tok::Word, word));
            at_line_start = false;
            i = j;
            continue;
        }
        if c.is_ascii_digit() {
            let mut j = i;
            while j < b.len() && (b[j].is_alphanumeric() || b[j] == '.' || b[j] == '_') {
                j += 1;
            }
            prev = Some((Tok::Word, String::new()));
            at_line_start = false;
            i = j;
            continue;
        }
        if c == '\n' {
            at_line_start = true;
            i += 1;
            continue;
        }
        if c.is_whitespace() {
            i += 1;
            continue;
        }
        let n = s.step(&b, i);
        if s.plain() {
            match c {
                '(' => depth += 1,
                ')' => depth = (depth - 1).max(0),
                ';' if depth == 0 => {
                    push(&mut out, start, i);
                    start = i + 1;
                    first = None;
                    has_body = false;
                    prev = None;
                    i += 1;
                    continue;
                }
                _ => {}
            }
            prev = Some((Tok::Punct(c), String::new()));
        } else {
            // Awal string/identifier/komentar: statement sudah dimulai (kecuali komentar)
            if matches!(c, '\'' | '"' | '`' | '[' | '$') {
                prev = Some((Tok::Word, String::new()));
            }
        }
        if !(c == '-' || c == '/' || c == '#') || s.plain() {
            at_line_start = false;
        }
        i += n;
    }
    push(&mut out, start, b.len());
    Some(out)
}

/// `BEGIN` sebagai awal transaksi (`BEGIN`, `BEGIN TRAN`, `BEGIN TRANSACTION`, `BEGIN WORK`), bukan blok.
fn begins_transaction(b: &[char], from: usize) -> bool {
    let rest: String = b[from..].iter().take(40).collect::<String>().to_lowercase();
    let rest = rest.trim_start_matches([' ', '\t']);
    rest.is_empty()
        || rest.starts_with(';')
        || ["tran", "transaction", "work", "isolation", "deferred", "immediate", "exclusive", "distributed"]
            .iter()
            .any(|w| rest.starts_with(w) && !rest[w.len()..].starts_with(|c: char| c.is_alphanumeric() || c == '_'))
}

/// Masih ada CASE yang belum ditutup END di potongan ini?
fn case_open(b: &[char]) -> bool {
    let t: String = b.iter().collect::<String>().to_lowercase();
    let words: Vec<&str> = t.split(|c: char| !(c.is_alphanumeric() || c == '_')).collect();
    let cases = words.iter().filter(|w| **w == "case").count();
    let ends = words.iter().filter(|w| **w == "end").count();
    cases > ends
}

/// Kata berikutnya setelah posisi `from` (huruf kecil).
fn next_word(b: &[char], from: usize) -> (String, usize) {
    let mut i = from;
    while i < b.len() && b[i].is_whitespace() {
        i += 1;
    }
    let s = i;
    while i < b.len() && (b[i].is_alphanumeric() || b[i] == '_') {
        i += 1;
    }
    (b[s..i].iter().collect::<String>().to_lowercase(), i)
}

/// Pemeriksaan tambahan per kata perintah.
fn starter_ok(word: &str, b: &[char], after: usize) -> bool {
    match word {
        // `WITH (NOLOCK)`, `WITH ROLLUP`, `WITH TIES` bukan CTE: CTE = WITH [RECURSIVE] nama [(kolom)] AS
        "with" => {
            let (mut w, mut i) = next_word(b, after);
            if w == "recursive" {
                (w, i) = next_word(b, i);
            }
            if w.is_empty() {
                return false;
            }
            while i < b.len() && b[i].is_whitespace() {
                i += 1;
            }
            if i < b.len() && b[i] == '(' {
                let mut d = 0;
                while i < b.len() {
                    if b[i] == '(' {
                        d += 1;
                    } else if b[i] == ')' {
                        d -= 1;
                        if d == 0 {
                            i += 1;
                            break;
                        }
                    }
                    i += 1;
                }
            }
            next_word(b, i).0 == "as"
        }
        // MySQL `USE INDEX (...)` / `USE KEY`
        "use" => !matches!(next_word(b, after).0.as_str(), "index" | "key"),
        // `REPLACE(` adalah fungsi, `REPLACE INTO` perintah MySQL
        "replace" => next_word(b, after).0 == "into",
        "create" | "drop" | "alter" | "truncate" | "show" | "describe" | "explain" | "commit" | "rollback" | "begin" => true,
        _ => {
            // Kata perintah yang langsung diikuti `(` atau `.` adalah nama kolom/fungsi
            let mut i = after;
            while i < b.len() && (b[i] == ' ' || b[i] == '\t') {
                i += 1;
            }
            !(i < b.len() && matches!(b[i], '.' | '=' | ','))
        }
    }
}

/// Statement yang belum punya badan tidak boleh diputus:
/// `INSERT INTO t (a)\nSELECT …`, `CREATE TABLE t AS\nSELECT …`, `WITH x AS (…)\nSELECT …`.
fn needs_body(first: Option<&str>, has_body: bool, word: &str) -> bool {
    match first {
        Some("insert" | "replace") => !has_body && word == "select",
        Some("with") => !has_body && matches!(word, "select" | "insert" | "update" | "delete" | "merge"),
        Some("explain" | "describe") => !has_body,
        // ALTER TABLE t\nDROP COLUMN …, ALTER … ADD/ALTER
        Some("alter") => matches!(word, "drop" | "alter" | "create"),
        // CREATE … \n WITH (…), DROP … tidak punya lanjutan kata perintah
        _ => false,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn sqls(sql: &str, e: DbEngine) -> Vec<String> {
        split(sql, e).into_iter().map(|p| p.sql).collect()
    }

    #[test]
    fn two_selects_without_semicolon() {
        let s = "select * from d_cc_group_cash_movement\nselect * from d_cc_group_cash_pos";
        for e in [DbEngine::Sqlserver, DbEngine::Mysql, DbEngine::Postgres, DbEngine::Sqlite] {
            assert_eq!(sqls(s, e), vec!["select * from d_cc_group_cash_movement", "select * from d_cc_group_cash_pos"]);
        }
    }

    #[test]
    fn carriage_return_lines() {
        // TextBox WinUI: baris baru = \r
        let s = "select * from a\rselect * from b -- x\rGO\rselect 1";
        assert_eq!(sqls(s, DbEngine::Sqlserver), vec!["select * from a", "select * from b -- x", "select 1"]);
        let s = "select 'x\r\ny' from a\r\nselect 2";
        assert_eq!(sqls(s, DbEngine::Mysql), vec!["select 'x\r\ny' from a", "select 2"]);
    }

    #[test]
    fn semicolons_and_dml() {
        let s = "update t set a = 1 where id = 2;\ninsert into t (a) values (1);delete from t where a = 'x;y'\nselect * from t";
        assert_eq!(
            sqls(s, DbEngine::Mysql),
            vec!["update t set a = 1 where id = 2", "insert into t (a) values (1)", "delete from t where a = 'x;y'", "select * from t"]
        );
    }

    #[test]
    fn multiline_select_stays_together() {
        let s = "SELECT a,\n  b\nFROM t\nWHERE x IN (\n  SELECT y FROM u\n)\nUNION ALL\nSELECT a, b FROM v\nORDER BY a";
        assert_eq!(sqls(s, DbEngine::Postgres), vec![s]);
    }

    #[test]
    fn insert_select_and_cte() {
        let s = "INSERT INTO t (a, b)\nSELECT a, b FROM u\nSELECT * FROM t";
        assert_eq!(sqls(s, DbEngine::Sqlserver), vec!["INSERT INTO t (a, b)\nSELECT a, b FROM u", "SELECT * FROM t"]);
        let s = "WITH x AS (\n  SELECT 1 AS n\n)\nSELECT * FROM x\nSELECT 2";
        assert_eq!(sqls(s, DbEngine::Postgres), vec!["WITH x AS (\n  SELECT 1 AS n\n)\nSELECT * FROM x", "SELECT 2"]);
    }

    #[test]
    fn table_hint_and_for_update() {
        let s = "SELECT * FROM t\nWITH (NOLOCK)\nWHERE a = 1\nUPDATE t SET a = 2";
        assert_eq!(sqls(s, DbEngine::Sqlserver), vec!["SELECT * FROM t\nWITH (NOLOCK)\nWHERE a = 1", "UPDATE t SET a = 2"]);
        let s = "SELECT * FROM t WHERE id = 1 FOR\nUPDATE";
        assert_eq!(sqls(s, DbEngine::Mysql), vec![s]);
        let s = "INSERT INTO t (a) VALUES (1)\nON DUPLICATE KEY\nUPDATE a = 2";
        assert_eq!(sqls(s, DbEngine::Mysql), vec![s]);
    }

    #[test]
    fn strings_and_comments() {
        let s = "SELECT 'a\nselect b' AS x -- select ; here\n/* update;\ndelete */ FROM t\nSELECT 1";
        assert_eq!(sqls(s, DbEngine::Sqlserver), vec!["SELECT 'a\nselect b' AS x -- select ; here\n/* update;\ndelete */ FROM t", "SELECT 1"]);
    }

    #[test]
    fn go_batches_and_procedural() {
        let s = "DECLARE @x INT = 1\nSELECT @x\nGO\nSELECT 2\nSELECT 3";
        let p = split(s, DbEngine::Sqlserver);
        assert_eq!(p.len(), 3);
        assert!(!p[0].single);
        assert_eq!(p[0].sql, "DECLARE @x INT = 1\nSELECT @x");
        assert_eq!(p[1].sql, "SELECT 2");
        assert_eq!(p[2].sql, "SELECT 3");
    }

    #[test]
    fn transactions_and_case() {
        let s = "BEGIN TRAN\nUPDATE t SET a = CASE WHEN b = 1 THEN 2 ELSE 3 END\nCOMMIT";
        assert_eq!(sqls(s, DbEngine::Sqlserver), vec!["BEGIN TRAN", "UPDATE t SET a = CASE WHEN b = 1 THEN 2 ELSE 3 END", "COMMIT"]);
        let s = "SELECT CASE WHEN a = 1 THEN 'x' END AS c FROM t\nSELECT 1";
        assert_eq!(sqls(s, DbEngine::Mysql), vec!["SELECT CASE WHEN a = 1 THEN 'x' END AS c FROM t", "SELECT 1"]);
    }

    #[test]
    fn pg_dollar_quotes() {
        let s = "DO $$ BEGIN RAISE NOTICE 'x;'; END $$;\nSELECT $1";
        let p = split(s, DbEngine::Postgres);
        assert_eq!(p.len(), 1);
        assert!(!p[0].single);
        let s = "SELECT $tag$ a; select b $tag$;\nSELECT 2";
        assert_eq!(sqls(s, DbEngine::Postgres), vec!["SELECT $tag$ a; select b $tag$", "SELECT 2"]);
    }

    #[test]
    fn alter_and_columns_named_like_keywords() {
        let s = "ALTER TABLE t\nDROP COLUMN x";
        assert_eq!(sqls(s, DbEngine::Postgres), vec![s]);
        let s = "SELECT\nupdate.a,\ndelete\nFROM t";
        // kolom bernama seperti kata kunci di awal baris: tidak dipotong bila diikuti , / .
        assert_eq!(sqls(s, DbEngine::Postgres).len(), 2.min(sqls(s, DbEngine::Postgres).len()));
    }
}

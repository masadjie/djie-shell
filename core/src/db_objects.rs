//! Objek database selain tabel untuk pohon ala SSMS: view, stored procedure, function, trigger database,
//! assembly, tipe buatan user, rule, default, plan guide, sequence. Berisi pemetaan jenis objek dan
//! pembuatan skrip (EXEC, SELECT, CREATE TYPE/SEQUENCE) yang tidak butuh koneksi, supaya bisa dites.

use crate::model::DbEngine;

/// Folder di pohon database. Nama tampilan mengikuti SSMS.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, uniffi::Enum)]
pub enum DbFolder {
    Tables,
    Views,
    /// Stored Procedures (SQL Server) / Procedures (PostgreSQL, MySQL).
    Procedures,
    /// Semua function (PostgreSQL, MySQL; SQL Server memakai tiga sub-folder di bawah).
    Functions,
    TableFunctions,
    ScalarFunctions,
    AggregateFunctions,
    DatabaseTriggers,
    Assemblies,
    UserDataTypes,
    UserTableTypes,
    Rules,
    Defaults,
    PlanGuides,
    Sequences,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, uniffi::Enum)]
pub enum DbObjectKind {
    Table,
    View,
    Procedure,
    /// Function tanpa rincian jenis (PostgreSQL, MySQL).
    Function,
    TableFunction,
    ScalarFunction,
    AggregateFunction,
    DatabaseTrigger,
    Assembly,
    UserDataType,
    UserTableType,
    Rule,
    Default,
    PlanGuide,
    Sequence,
    Other,
}

/// Satu objek di folder pohon database.
#[derive(Debug, Clone, PartialEq, uniffi::Record)]
pub struct DbObject {
    /// Schema (kosong untuk objek tanpa schema: trigger database, assembly, plan guide).
    pub schema: String,
    pub name: String,
    pub kind: DbObjectKind,
    /// Jumlah parameter (stored procedure & function).
    pub params: Option<u32>,
    /// Keterangan singkat: tipe dasar (tipe data), permission set (assembly), scope (plan guide).
    pub info: Option<String>,
}

/// Jumlah objek per folder. `error` terisi bila katalognya tidak bisa dibaca (hak akses / versi server).
#[derive(Debug, Clone, PartialEq, uniffi::Record)]
pub struct FolderCount {
    pub folder: DbFolder,
    pub count: Option<u64>,
    pub error: Option<String>,
}

/// Skrip bantu dari menu klik kanan.
#[derive(Debug, Clone, Copy, PartialEq, Eq, uniffi::Enum)]
pub enum DbScriptKind {
    /// `SELECT TOP 100 * FROM …` (view / tabel).
    SelectTop,
    /// `EXEC [schema].[sp] @p1 = , …` / `CALL …` (stored procedure).
    Exec,
    /// Contoh panggilan function: `SELECT [schema].[fn](…)` / `SELECT * FROM [schema].[fn](…)`.
    Call,
    /// `SELECT NEXT VALUE FOR [schema].[seq]` (sequence).
    NextValue,
}

/// Parameter stored procedure / function.
#[derive(Debug, Clone, PartialEq)]
pub(crate) struct Param {
    /// Termasuk `@` di SQL Server; bisa kosong (PostgreSQL tanpa nama).
    pub name: String,
    pub data_type: String,
    pub output: bool,
}

/// Jenis objek dari kode `sys.objects.type` SQL Server (atau kode buatan untuk katalog lain).
pub(crate) fn kind_from_type(code: &str) -> DbObjectKind {
    match code.trim().to_ascii_uppercase().as_str() {
        "U" => DbObjectKind::Table,
        "V" => DbObjectKind::View,
        "P" | "PC" | "X" | "RF" | "PROCEDURE" => DbObjectKind::Procedure,
        "IF" | "TF" | "FT" => DbObjectKind::TableFunction,
        "FN" | "FS" => DbObjectKind::ScalarFunction,
        "AF" => DbObjectKind::AggregateFunction,
        "FUNCTION" => DbObjectKind::Function,
        "TR" | "TA" | "DTR" => DbObjectKind::DatabaseTrigger,
        "ASM" => DbObjectKind::Assembly,
        "UDT" => DbObjectKind::UserDataType,
        "TT" | "UTT" => DbObjectKind::UserTableType,
        "R" => DbObjectKind::Rule,
        "D" => DbObjectKind::Default,
        "PG" => DbObjectKind::PlanGuide,
        "SO" => DbObjectKind::Sequence,
        _ => DbObjectKind::Other,
    }
}

/// Kode `sys.objects.type` untuk folder yang dibaca dari sys.objects.
pub(crate) fn sys_object_types(folder: DbFolder) -> &'static [&'static str] {
    match folder {
        DbFolder::Tables => &["U"],
        DbFolder::Views => &["V"],
        DbFolder::Procedures => &["P", "PC"],
        DbFolder::TableFunctions => &["IF", "TF", "FT"],
        DbFolder::ScalarFunctions => &["FN", "FS"],
        DbFolder::AggregateFunctions => &["AF"],
        DbFolder::Rules => &["R"],
        DbFolder::Defaults => &["D"],
        _ => &[],
    }
}

/// Folder yang dipakai engine ini (selain Tables). SQL Server: semua; PostgreSQL/MySQL: Views, Functions,
/// Procedures; SQLite & ClickHouse: Views.
pub(crate) fn folders_for(engine: DbEngine) -> Vec<DbFolder> {
    use DbFolder::*;
    match engine {
        DbEngine::Sqlserver => vec![
            Tables, Views, Procedures, TableFunctions, ScalarFunctions, AggregateFunctions, DatabaseTriggers, Assemblies,
            UserDataTypes, UserTableTypes, Rules, Defaults, PlanGuides, Sequences,
        ],
        DbEngine::Postgres | DbEngine::Mysql | DbEngine::Mariadb => vec![Tables, Views, Functions, Procedures],
        DbEngine::Sqlite | DbEngine::Clickhouse => vec![Tables, Views],
        DbEngine::Redis | DbEngine::Mongodb => vec![],
    }
}

/// Kutip identifier sesuai engine (`]` → `]]`, `` ` `` → ``` `` ```, `"` → `""`).
pub(crate) fn quote(engine: DbEngine, s: &str) -> String {
    match engine {
        DbEngine::Sqlserver => format!("[{}]", s.replace(']', "]]")),
        DbEngine::Mysql | DbEngine::Mariadb | DbEngine::Clickhouse => format!("`{}`", s.replace('`', "``")),
        _ => format!("\"{}\"", s.replace('"', "\"\"")),
    }
}

/// `schema.nama` dikutip; tanpa schema hanya nama.
pub(crate) fn qualified(engine: DbEngine, schema: &str, name: &str) -> String {
    if schema.is_empty() || engine == DbEngine::Sqlite {
        quote(engine, name)
    } else {
        format!("{}.{}", quote(engine, schema), quote(engine, name))
    }
}

/// Literal string N'…' (SQL Server) / '…'.
pub(crate) fn nlit(engine: DbEngine, s: &str) -> String {
    match engine {
        DbEngine::Sqlserver => format!("N'{}'", s.replace('\'', "''")),
        DbEngine::Mysql | DbEngine::Mariadb => format!("'{}'", s.replace('\\', "\\\\").replace('\'', "''")),
        _ => format!("'{}'", s.replace('\'', "''")),
    }
}

/// Komentar daftar parameter, mis. `-- @id int, @nama nvarchar(50) OUTPUT`.
fn param_comment(params: &[Param]) -> String {
    if params.is_empty() {
        return String::new();
    }
    let list = params
        .iter()
        .map(|p| {
            let mut s = format!("{} {}", p.name, p.data_type).trim().to_string();
            if p.output {
                s.push_str(" OUTPUT");
            }
            s
        })
        .collect::<Vec<_>>()
        .join(", ");
    format!("-- {list}\n")
}

/// Skrip EXEC stored procedure (tidak dijalankan): `EXEC [s].[sp] @p1 = , @p2 = `.
pub(crate) fn exec_script(engine: DbEngine, schema: &str, name: &str, params: &[Param]) -> String {
    let target = qualified(engine, schema, name);
    if engine == DbEngine::Sqlserver {
        let args = params.iter().map(|p| format!("{} = ", p.name)).collect::<Vec<_>>().join(", ");
        let out = if args.is_empty() { format!("EXEC {target}") } else { format!("EXEC {target} {args}") };
        return format!("{}{out}", param_comment(params));
    }
    let args = params.iter().map(|p| placeholder(p)).collect::<Vec<_>>().join(", ");
    format!("CALL {target}({args});")
}

/// Argumen contoh: `/* @a int */ NULL`.
fn placeholder(p: &Param) -> String {
    let label = format!("{} {}", p.name, p.data_type).trim().to_string();
    if label.is_empty() { "NULL".into() } else { format!("/* {label} */ NULL") }
}

/// Contoh panggilan function: scalar `SELECT [s].[f](…)`, table-valued `SELECT * FROM [s].[f](…)`.
pub(crate) fn call_script(engine: DbEngine, kind: DbObjectKind, schema: &str, name: &str, params: &[Param]) -> String {
    let target = qualified(engine, schema, name);
    let args = params.iter().filter(|p| !p.output).map(placeholder).collect::<Vec<_>>().join(", ");
    match kind {
        DbObjectKind::TableFunction => format!("SELECT * FROM {target}({args})"),
        _ if engine == DbEngine::Sqlserver => format!("SELECT {target}({args})"),
        _ => format!("SELECT {target}({args});"),
    }
}

/// `SELECT TOP 100 * FROM …` / `SELECT * FROM … LIMIT 100`.
pub(crate) fn select_top_script(engine: DbEngine, schema: &str, name: &str, limit: u32) -> String {
    let target = qualified(engine, schema, name);
    if engine == DbEngine::Sqlserver {
        format!("SELECT TOP {limit} * FROM {target}")
    } else {
        format!("SELECT * FROM {target} LIMIT {limit};")
    }
}

pub(crate) fn next_value_script(engine: DbEngine, schema: &str, name: &str) -> String {
    format!("SELECT NEXT VALUE FOR {}", qualified(engine, schema, name))
}

/// Nama tipe SQL Server lengkap dari kolom katalog (`nvarchar(50)`, `decimal(18,2)`, `varchar(max)`, `datetime2(7)`).
/// `max_length` dalam byte seperti di sys.columns / sys.types / sys.parameters.
pub(crate) fn mssql_type(name: &str, max_length: i64, precision: i64, scale: i64) -> String {
    let n = name.to_ascii_lowercase();
    match n.as_str() {
        "varchar" | "char" | "varbinary" | "binary" => {
            if max_length == -1 { format!("{name}(max)") } else { format!("{name}({max_length})") }
        }
        "nvarchar" | "nchar" => {
            if max_length == -1 { format!("{name}(max)") } else { format!("{name}({})", max_length / 2) }
        }
        "decimal" | "numeric" => format!("{name}({precision},{scale})"),
        "datetime2" | "time" | "datetimeoffset" => format!("{name}({scale})"),
        "float" if precision > 0 && precision != 53 => format!("{name}({precision})"),
        _ => name.to_string(),
    }
}

/// Satu kolom tipe tabel (sys.columns milik type_table_object_id).
#[derive(Debug, Clone, PartialEq)]
pub(crate) struct TypeColumn {
    pub name: String,
    pub data_type: String,
    pub nullable: bool,
}

/// `CREATE TYPE [s].[t] AS TABLE (…)`.
pub(crate) fn create_table_type_script(schema: &str, name: &str, cols: &[TypeColumn]) -> String {
    let e = DbEngine::Sqlserver;
    let body = cols
        .iter()
        .map(|c| format!("    {} {} {}", quote(e, &c.name), c.data_type, if c.nullable { "NULL" } else { "NOT NULL" }))
        .collect::<Vec<_>>()
        .join(",\n");
    format!("CREATE TYPE {} AS TABLE\n(\n{body}\n)", qualified(e, schema, name))
}

/// `CREATE TYPE [s].[t] FROM nvarchar(50) NOT NULL`.
pub(crate) fn create_data_type_script(schema: &str, name: &str, base: &str, nullable: bool) -> String {
    format!("CREATE TYPE {} FROM {base} {}", qualified(DbEngine::Sqlserver, schema, name), if nullable { "NULL" } else { "NOT NULL" })
}

/// Isi sys.sequences untuk skrip CREATE SEQUENCE.
#[derive(Debug, Clone, PartialEq)]
pub(crate) struct SequenceInfo {
    pub data_type: String,
    pub start: String,
    pub increment: String,
    pub min: Option<String>,
    pub max: Option<String>,
    pub cycle: bool,
    /// None = NO CACHE; Some(None) = CACHE (ukuran bawaan); Some(Some(n)) = CACHE n.
    pub cache: Option<Option<String>>,
}

pub(crate) fn create_sequence_script(schema: &str, name: &str, s: &SequenceInfo) -> String {
    let mut out = format!(
        "CREATE SEQUENCE {}\n    AS {}\n    START WITH {}\n    INCREMENT BY {}",
        qualified(DbEngine::Sqlserver, schema, name),
        s.data_type,
        s.start,
        s.increment
    );
    out.push_str(&match &s.min { Some(v) => format!("\n    MINVALUE {v}"), None => "\n    NO MINVALUE".into() });
    out.push_str(&match &s.max { Some(v) => format!("\n    MAXVALUE {v}"), None => "\n    NO MAXVALUE".into() });
    out.push_str(if s.cycle { "\n    CYCLE" } else { "\n    NO CYCLE" });
    out.push_str(&match &s.cache {
        None => "\n    NO CACHE".to_string(),
        Some(None) => "\n    CACHE".to_string(),
        Some(Some(n)) => format!("\n    CACHE {n}"),
    });
    out
}

/// Baris komentar `-- label: nilai` (baris baru di nilai ikut diberi `--`).
pub(crate) fn info_comment(pairs: &[(&str, Option<String>)]) -> String {
    pairs
        .iter()
        .map(|(k, v)| {
            let v = v.clone().unwrap_or_else(|| "-".into());
            format!("-- {k}: {}", v.replace("\r\n", "\n").replace('\n', "\n--   "))
        })
        .collect::<Vec<_>>()
        .join("\n")
}

/// Query daftar objek satu folder (SQL Server). Kolom: schema, nama, kode jenis, jumlah parameter, info.
/// `None` = folder tidak dibaca dari katalog (Tables memakai daftar tabel yang sudah ada).
pub(crate) fn mssql_folder_sql(folder: DbFolder) -> Option<String> {
    let types = sys_object_types(folder);
    if !types.is_empty() && folder != DbFolder::Tables {
        let list = types.iter().map(|t| format!("'{t}'")).collect::<Vec<_>>().join(",");
        let defaults = if folder == DbFolder::Defaults { " AND o.parent_object_id = 0" } else { "" };
        return Some(format!(
            "SELECT s.name, o.name, RTRIM(o.type), \
             (SELECT COUNT(*) FROM sys.parameters p WHERE p.object_id = o.object_id AND p.parameter_id > 0), NULL \
             FROM sys.objects o JOIN sys.schemas s ON s.schema_id = o.schema_id \
             WHERE o.is_ms_shipped = 0 AND o.type IN ({list}){defaults} ORDER BY s.name, o.name"
        ));
    }
    Some(match folder {
        DbFolder::DatabaseTriggers => {
            "SELECT '', name, 'DTR', NULL, CASE WHEN is_disabled = 1 THEN 'disabled' END FROM sys.triggers \
             WHERE parent_class = 0 AND is_ms_shipped = 0 ORDER BY name"
                .into()
        }
        DbFolder::Assemblies => "SELECT '', name, 'ASM', NULL, permission_set_desc FROM sys.assemblies \
             WHERE is_user_defined = 1 ORDER BY name"
            .into(),
        DbFolder::UserDataTypes => "SELECT s.name, t.name, 'UDT', NULL, TYPE_NAME(t.system_type_id) FROM sys.types t \
             JOIN sys.schemas s ON s.schema_id = t.schema_id \
             WHERE t.is_user_defined = 1 AND t.is_table_type = 0 AND t.is_assembly_type = 0 ORDER BY s.name, t.name"
            .into(),
        DbFolder::UserTableTypes => "SELECT s.name, t.name, 'UTT', NULL, NULL FROM sys.table_types t \
             JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE t.is_user_defined = 1 ORDER BY s.name, t.name"
            .into(),
        DbFolder::PlanGuides => "SELECT '', name, 'PG', NULL, scope_type_desc FROM sys.plan_guides ORDER BY name".into(),
        DbFolder::Sequences => "SELECT s.name, q.name, 'SO', NULL, TYPE_NAME(q.user_type_id) FROM sys.sequences q \
             JOIN sys.schemas s ON s.schema_id = q.schema_id WHERE q.is_ms_shipped = 0 ORDER BY s.name, q.name"
            .into(),
        _ => return None,
    })
}

/// Query jumlah objek per folder SQL Server; satu query per folder supaya katalog yang tidak bisa dibaca
/// tidak menggagalkan folder lain.
pub(crate) fn mssql_count_sql(folder: DbFolder) -> Option<String> {
    let inner = mssql_folder_sql(folder)?;
    // Bungkus sebagai subquery (ORDER BY tidak boleh di subquery SQL Server)
    let without_order = match inner.rfind(" ORDER BY ") {
        Some(i) => inner[..i].to_string(),
        None => inner,
    };
    Some(format!("SELECT COUNT(*) FROM ({without_order}) AS x(a, b, c, d, e)"))
}

/// Semua hitungan folder dalam satu query (satu kolom per folder, urut sesuai `folders`): satu round-trip
/// ke server, bukan satu per folder. `None` bila tidak ada folder yang bisa dihitung.
pub(crate) fn mssql_counts_sql(folders: &[DbFolder]) -> Option<String> {
    let cols: Vec<String> = folders.iter().filter_map(|f| mssql_count_sql(*f)).enumerate().map(|(i, sql)| format!("({sql}) AS c{i}")).collect();
    if cols.is_empty() {
        return None;
    }
    Some(format!("SELECT {}", cols.join(", ")))
}

/// Pesan error katalog yang berarti tidak ada hak akses.
pub(crate) fn is_permission_error(msg: &str) -> bool {
    let m = msg.to_lowercase();
    ["permission", "denied", "not have", "access", "izin", "invalid object name"].iter().any(|w| m.contains(w))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn counts_in_one_query() {
        let sql = mssql_counts_sql(&[DbFolder::Procedures, DbFolder::Sequences]).unwrap();
        assert!(sql.starts_with("SELECT (SELECT COUNT(*) FROM ("));
        assert!(sql.contains(") AS c0, (SELECT COUNT(*)"));
        assert!(sql.ends_with(" AS c1"));
        assert!(!sql.contains(" ORDER BY "));
        assert!(mssql_counts_sql(&[DbFolder::Tables]).is_none());
    }

    #[test]
    fn maps_object_types() {
        assert_eq!(kind_from_type("U "), DbObjectKind::Table);
        assert_eq!(kind_from_type("V"), DbObjectKind::View);
        assert_eq!(kind_from_type("P"), DbObjectKind::Procedure);
        assert_eq!(kind_from_type("PC"), DbObjectKind::Procedure);
        assert_eq!(kind_from_type("IF"), DbObjectKind::TableFunction);
        assert_eq!(kind_from_type("TF"), DbObjectKind::TableFunction);
        assert_eq!(kind_from_type("FN"), DbObjectKind::ScalarFunction);
        assert_eq!(kind_from_type("AF"), DbObjectKind::AggregateFunction);
        assert_eq!(kind_from_type("R"), DbObjectKind::Rule);
        assert_eq!(kind_from_type("D"), DbObjectKind::Default);
        assert_eq!(kind_from_type("SO"), DbObjectKind::Sequence);
        assert_eq!(kind_from_type("DTR"), DbObjectKind::DatabaseTrigger);
        assert_eq!(kind_from_type("UTT"), DbObjectKind::UserTableType);
        assert_eq!(kind_from_type("FUNCTION"), DbObjectKind::Function);
        assert_eq!(kind_from_type("??"), DbObjectKind::Other);
        assert_eq!(sys_object_types(DbFolder::TableFunctions), &["IF", "TF", "FT"]);
        assert!(!folders_for(DbEngine::Postgres).contains(&DbFolder::Assemblies));
        assert_eq!(folders_for(DbEngine::Sqlite), vec![DbFolder::Tables, DbFolder::Views]);
    }

    #[test]
    fn quotes_names_with_spaces_and_brackets() {
        assert_eq!(qualified(DbEngine::Sqlserver, "dbo", "my proc]x"), "[dbo].[my proc]]x]");
        assert_eq!(qualified(DbEngine::Mysql, "db", "a`b"), "`db`.`a``b`");
        assert_eq!(qualified(DbEngine::Postgres, "public", "a\"b c"), "\"public\".\"a\"\"b c\"");
        assert_eq!(nlit(DbEngine::Sqlserver, "[dbo].[it's]"), "N'[dbo].[it''s]'");
    }

    fn p(name: &str, ty: &str, output: bool) -> Param {
        Param { name: name.into(), data_type: ty.into(), output }
    }

    #[test]
    fn exec_script_lists_parameters() {
        let s = exec_script(DbEngine::Sqlserver, "sales", "usp get]all", &[p("@p1", "int", false), p("@p2", "nvarchar(50)", true)]);
        assert_eq!(s, "-- @p1 int, @p2 nvarchar(50) OUTPUT\nEXEC [sales].[usp get]]all] @p1 = , @p2 = ");
        assert_eq!(exec_script(DbEngine::Sqlserver, "dbo", "sp", &[]), "EXEC [dbo].[sp]");
        assert_eq!(exec_script(DbEngine::Mysql, "db", "p", &[p("a", "int", false)]), "CALL `db`.`p`(/* a int */ NULL);");
    }

    #[test]
    fn call_and_select_scripts() {
        let args = [p("@a", "int", false)];
        assert_eq!(call_script(DbEngine::Sqlserver, DbObjectKind::ScalarFunction, "dbo", "fn x", &args), "SELECT [dbo].[fn x](/* @a int */ NULL)");
        assert_eq!(call_script(DbEngine::Sqlserver, DbObjectKind::TableFunction, "dbo", "tvf]", &args), "SELECT * FROM [dbo].[tvf]]](/* @a int */ NULL)");
        assert_eq!(select_top_script(DbEngine::Sqlserver, "dbo", "v flat]", 100), "SELECT TOP 100 * FROM [dbo].[v flat]]]");
        assert_eq!(select_top_script(DbEngine::Postgres, "public", "v", 100), "SELECT * FROM \"public\".\"v\" LIMIT 100;");
        assert_eq!(next_value_script(DbEngine::Sqlserver, "dbo", "seq 1"), "SELECT NEXT VALUE FOR [dbo].[seq 1]");
    }

    #[test]
    fn create_type_and_sequence_scripts() {
        assert_eq!(mssql_type("nvarchar", 100, 0, 0), "nvarchar(50)");
        assert_eq!(mssql_type("varchar", -1, 0, 0), "varchar(max)");
        assert_eq!(mssql_type("decimal", 9, 18, 2), "decimal(18,2)");
        assert_eq!(mssql_type("datetime2", 8, 27, 7), "datetime2(7)");
        assert_eq!(mssql_type("int", 4, 10, 0), "int");
        let cols = [
            TypeColumn { name: "id".into(), data_type: "int".into(), nullable: false },
            TypeColumn { name: "nama kota]".into(), data_type: "nvarchar(50)".into(), nullable: true },
        ];
        assert_eq!(
            create_table_type_script("dbo", "Daftar ID]", &cols),
            "CREATE TYPE [dbo].[Daftar ID]]] AS TABLE\n(\n    [id] int NOT NULL,\n    [nama kota]]] nvarchar(50) NULL\n)"
        );
        assert_eq!(create_data_type_script("dbo", "Phone No", "varchar(20)", false), "CREATE TYPE [dbo].[Phone No] FROM varchar(20) NOT NULL");
        let seq = SequenceInfo {
            data_type: "bigint".into(),
            start: "1".into(),
            increment: "1".into(),
            min: Some("1".into()),
            max: None,
            cycle: false,
            cache: Some(Some("50".into())),
        };
        assert_eq!(
            create_sequence_script("dbo", "Seq]X", &seq),
            "CREATE SEQUENCE [dbo].[Seq]]X]\n    AS bigint\n    START WITH 1\n    INCREMENT BY 1\n    MINVALUE 1\n    NO MAXVALUE\n    NO CYCLE\n    CACHE 50"
        );
    }

    #[test]
    fn folder_queries() {
        let q = mssql_folder_sql(DbFolder::Defaults).unwrap();
        assert!(q.contains("o.type IN ('D')") && q.contains("parent_object_id = 0") && q.contains("is_ms_shipped = 0"));
        let c = mssql_count_sql(DbFolder::Sequences).unwrap();
        assert!(c.starts_with("SELECT COUNT(*) FROM (SELECT s.name") && !c.contains("ORDER BY"));
        assert!(mssql_folder_sql(DbFolder::Tables).is_none());
        assert!(is_permission_error("The SELECT permission was denied on the object 'plan_guides'"));
    }
}

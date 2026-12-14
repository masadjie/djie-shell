//! djie-core — inti bersama Djie Shell untuk macOS (Swift) dan Windows (C#).
//!
//! Diekspor lewat UniFFI. Modul:
//! - [`model`]  : struktur data (Host, AuthMethod, ...)
//! - [`vault`]  : penyimpanan terenkripsi (Argon2id + XChaCha20-Poly1305)
//! - [`crypto`] : primitif enkripsi & format file

mod admin;
mod backup;
mod changelog;
mod crypto;
mod db;
mod db_objects;
mod docker;
mod error;
mod forward;
mod import;
mod keys;
mod model;
mod mstime;
mod proxy;
mod remote_run;
mod server_info;
mod shell;
mod sftp;
mod sql_split;
mod sql_target;
mod ssh;
mod stack;
mod team;
mod vault;

pub use admin::{cron_describe, cron_valid, AdminSystem, CronJob, CronLine, LogChunk, LogSource, ServerProcess, ServerAdmin, ServiceUnit};
pub use backup::{backup_database, backup_extension, backup_supported, drive_upload_backup, restore_database, BackupResult};
pub use changelog::{changelog, ChangelogItem, ChangelogRelease, ChangelogSection};
pub use error::CoreError;
pub use docker::{ComposeProject, DockerClient, DockerContainer, DockerDetail, DockerImage, DockerInfo, DockerNetwork, DockerPort, DockerStat, DockerVolume};
pub use db_objects::{DbFolder, DbObject, DbObjectKind, DbScriptKind, FolderCount};
pub use db::{ColumnHit, DbFilter, DbSession, DbTable, QueryResult, ScriptResult, StatementResult};
pub use sql_target::{CatalogHit, SqlTargetAction, SqlTargetAdvice};
pub use import::{import_detect, import_parse, ImportFormat, ImportReport, ImportScan, ImportedHost};
pub use model::{AuthMethod, Credential, DbConnection, DbEngine, EnvVar, ForwardKind, Host, HostProxy, PortForward, ProxyKind, SessionLog, Snippet, SshKey, SyncOutcome};
pub use proxy::proxy_stdio;
pub use remote_run::{run_remote, RemoteRun};
pub use server_info::{DiskInfo, ServerInfo, ServerMonitor, ServerSample};
pub use forward::LocalForward;
pub use shell::SshShell;
pub use sftp::{RemoteEntry, SftpClient, TransferProgress};
pub use ssh::SshTarget;
pub use stack::{LocalStack, StackComponent, StackService, StackSettings, StackState};
pub use team::{MemberStatus, TeamInfo, TeamInvite, TeamMember, TeamStatus};
pub use vault::{Vault, vault_exists};

uniffi::setup_scaffolding!();

/// Versi core, ditampilkan di Settings / About.
#[uniffi::export]
pub fn core_version() -> String {
    env!("CARGO_PKG_VERSION").to_string()
}

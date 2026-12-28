# Changelog

All notable changes to Djie Shell. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and versions follow [Semantic Versioning](https://semver.org/).

Indonesian version: [CHANGELOG.md](CHANGELOG.md) · Latest download: [Releases](https://github.com/masadjie/djie-shell/releases/latest) · Website: [masadjie.github.io/djie-shell](https://masadjie.github.io/djie-shell/)

---

## [Unreleased]

## [0.5.11] — 2026-12-28

### Fixed
- Saving a file in `nano` no longer fails when Enter is pressed before Ctrl is released, for example after Ctrl+O. Previously that Enter never reached the server. Ctrl+Backspace and Ctrl+/ in the terminal now work too. (macOS)

## [0.5.10] — 2026-12-27

### New
- **Desktop widgets.** See server traffic, CPU, RAM, and disk right on the desktop or in Notification Center. The Server widget shows one server you choose, and the All servers widget moves servers with problems to the top. Right-click the desktop → Edit Widgets → Djie Shell to add one. While a widget is installed and the app is running, servers are monitored in the background. Widgets only receive server names and usage numbers. (macOS)
- **Server refresh interval.** Choose 2, 5, 10, 30, or 60 seconds in the Dashboard. Longer intervals use less resources. (macOS)

### Fixed
- The app no longer uses CPU constantly because of the sidebar logo animation. (macOS)

## [0.5.9] — 2026-12-18

### New
- **Manage host groups.** Hover a group title on the Hosts page (or right-click it) to rename or delete the group. Renaming to another group's name merges the two after you confirm. Deleting a group keeps its hosts; they move to HOSTS. Right-click a host → Move to group to move it. The Group field in the host form suggests existing groups so a typo doesn't create a duplicate. Contributed by [@dimasardnsyh](https://github.com/dimasardnsyh) ([#16](https://github.com/masadjie/djie-shell/pull/16)). (macOS, Windows, Linux)
- **Collapse groups.** Click a group title on the Hosts page to collapse or expand its hosts, including the HOSTS section. The group menu has Expand all and Collapse all. The state is remembered per device. While searching, groups with matches are always open. Contributed by [@dimasardnsyh](https://github.com/dimasardnsyh) ([#16](https://github.com/masadjie/djie-shell/pull/16)). (macOS, Windows, Linux)

## [0.5.8] — 2026-12-14

### New
- **Login identities.** Save a username with a password or SSH key once under Keychain → Identities and use it for many hosts. Changes to an identity apply to every host that uses it, including on other devices through sync. Suggested by [@arifjsn](https://github.com/arifjsn) ([#15](https://github.com/masadjie/djie-shell/issues/15)). (macOS, Windows, Linux)
- **Terminal Workspace.** Combine several SSH sessions and local terminals in one tab with panes. Split right or down, resize, or pick a layout preset. (Windows)
- **Docking.** Drag a tab to the edge of a pane to split it, or to the center to swap. Sessions stay connected while they move. (Windows)
- **Workspace shortcuts.** Ctrl+Shift+D and Ctrl+Shift+E split, Alt+arrows move focus, Ctrl+Shift+Enter maximizes, Ctrl+Shift+W closes a pane. (Windows)
- **Per-pane broadcast.** Send input to all panes or only selected ones. Risky commands such as `rm -rf` and `shutdown` ask for confirmation first. (Windows)
- **Saved workspaces.** Save the layout and each pane's host, then reopen it from the + menu. Passwords and terminal contents are not saved. (Windows)
- **Multiple query results.** Each statement in a SQL run shows its own result, stacked or in tabs, with CSV export per result. (macOS, Windows, Linux, iOS)
- **SSMS-style object folders.** The database tree groups Tables, Views, Programmability, Types, and Sequences with counts. Right-click to view a definition or script a SELECT or EXEC. (macOS, Windows, Linux)
- **Column suggestions after WHERE**, with data types. (macOS, Windows, Linux, iOS)
- **Database tabs.** Database connections open as tabs next to terminal tabs. (macOS, Windows, Linux)
- **Result grid.** Resizable columns, and copy a block of cells with ⌘C / Ctrl+C. (macOS, Windows, Linux, iOS)

### Changed
- Split on a tab now creates a Workspace, so it is no longer limited to 4 panes. Split & broadcast from the Dashboard supports up to 9 servers. (Windows)
- The SQL editor grows with its content. Run executes the selected text, or the whole editor when nothing is selected. (macOS, Windows, Linux, iOS)
- Clicking a result cell selects it instead of copying it. (Windows)

### Fixed
- Multi-line queries are no longer cut off after pressing F5. (Windows)
- SQL Server date columns (`datetime`, `date`, `time`, `datetimeoffset`) display in the same format as SSMS. (macOS, Windows, Linux, iOS)
- Opening a database or object folder no longer reloads the whole page. (Windows)
- Grids with many rows are lighter. (Windows)

## [0.5.7] — 2026-12-09

### New
- **Menu on the + button.** The + button in the tab bar lists hosts with search, plus local shells. ⇧⌘T / Ctrl+Shift+T still opens a local terminal directly. Contributed by [@dimasardnsyh](https://github.com/dimasardnsyh) ([#12](https://github.com/masadjie/djie-shell/pull/12)). (macOS, Windows, Linux)

### Fixed
- Links in the terminal open in the browser and can be copied from the right-click menu; they used to open a blank page. Contributed by [@dimasardnsyh](https://github.com/dimasardnsyh) ([#6](https://github.com/masadjie/djie-shell/issues/6), [#12](https://github.com/masadjie/djie-shell/pull/12)). (Windows)
- The Dashboard stays responsive with hundreds of servers. Connections are limited to 8 at a time and screen updates are lighter ([#7](https://github.com/masadjie/djie-shell/issues/7)). (macOS, Windows, Linux)

## [0.5.6] — 2026-12-06

### Fixed
- Deleting a host, snippet, port forward, database connection, or backup file always asks for confirmation. (macOS, Windows, Linux)
- The Linux version is no longer labeled beta.

## [0.5.5] — 2026-12-06

### New
- **Target database in the SQL tab.** A database picker above the editor for SQL Server, MySQL, and MariaDB. The target follows the tables in the query, `USE db`, and full `db.schema.table` names. Queries that change data are never moved automatically and always ask for confirmation. Idea and first implementation by [@dimasardnsyh](https://github.com/dimasardnsyh) ([#4](https://github.com/masadjie/djie-shell/issues/4), [#5](https://github.com/masadjie/djie-shell/pull/5)). (macOS, Windows, Linux)
- **Table suggestions across databases.** Table name autocomplete searches every accessible database and shows row counts. (macOS, Windows, Linux)
- **New About page**, including the other Djie apps. (macOS, Windows, Linux)
- **Create SSH keys from the host editor.** Generate an Ed25519 key or import one without leaving the host form. (macOS, Windows, Linux)
- **Linux on par with macOS and Windows.** Dashboard, Server Info, Server Admin, SFTP, Database, Docker, split & broadcast, Port Forwarding, Teams, Google Drive sync, host import, and version history are now on Linux.
- **Settings on Linux.** Theme, language, terminal theme and font size, autocomplete, auto-lock, and updates on one page (Ctrl+,).
- **Elegant theme on Linux.**
- **Local Server on Linux.** Nginx + PHP, MySQL, PostgreSQL, and MongoDB for x86_64 and aarch64.
- **Account page on Linux.**
- **Automatic updates on Linux.** The AppImage downloads and installs updates itself.
- Oh My Posh and Starship prompt icons display correctly in the Linux terminal.

### Fixed
- The Docker page no longer blanks the window when Docker isn't running, and connects on its own once Docker is ready. Reported by [@PurwadiPw](https://github.com/PurwadiPw) ([#3](https://github.com/masadjie/djie-shell/issues/3)). (macOS)
- PostgreSQL in Local Server stops right away without waiting for open connections. (macOS, Linux)

## [0.5.4] — 2026-12-03

### New
- **Settings page** (⌘, / Ctrl+,). Theme, language, terminal theme and font size, autocomplete, Touch ID / Windows Hello, auto-lock, and updates. (macOS, Windows)
- **Elegant theme**, alongside Calm and Aurora. (macOS, Windows)
- **Calm theme** as the default look. The previous look remains available as Aurora. (macOS, Windows)
- **Automatic unlock.** The vault key is stored in the macOS Keychain or Windows Credential Manager, with an auto-lock option. (macOS, Windows)
- **Automatic updates on Windows.** The installer is downloaded and installed from inside the app ([#1](https://github.com/masadjie/djie-shell/issues/1)).
- **PuTTY-style copy and paste on Windows.** Selected text is copied immediately and right-click pastes ([#2](https://github.com/masadjie/djie-shell/issues/2)).
- **Version history** on the About page. (macOS, Windows)
- **Termius-format CSV import**, including groups, tags, and passwords.

### Changed
- The sidebar is grouped into collapsible categories. (macOS, Windows)
- The Docker container list has columns for status, ports, CPU, and memory. (macOS, Windows)
- Donations through [Saweria](https://saweria.co/adjiedotapk) with QRIS, GoPay, OVO, DANA, or LinkAja.

### Fixed
- Updates on Windows download the installer for the PC's architecture ([#1](https://github.com/masadjie/djie-shell/issues/1)).
- SSH-based features can log in to servers that use Tailscale SSH. (macOS, Windows, Linux, iOS)
- The Start, Stop, and Restart buttons for Docker containers are clickable again. (macOS, Windows)

## [0.5.3] — 2026-12-01

### New
- **Host import** from PuTTY, WinSCP, MobaXterm, `~/.ssh/config`, or CSV, with a preview before saving. Groups, private keys, WinSCP passwords, and ProxyJump are imported too. (macOS, Windows)

## [0.5.2] — 2026-11-26

### New
- **Sudo password fill.** When the terminal asks for a sudo password, the host's saved password can be filled with Tab. It is never filled automatically and never broadcast. (macOS, Windows)

## [0.5.1] — 2026-11-23

### Fixed
- Oh My Posh, Starship, and Powerlevel prompt icons no longer show as boxes. (macOS, Windows)
- Team admins no longer become members after switching Google accounts. (macOS, Windows)
- Team sync times follow the app language. (macOS)
- Broadcast no longer forwards automatic terminal replies to other panes. (macOS, Windows)

## [0.5.0] — 2026-11-21

### New
- **Indonesian and English**, following the system language or chosen manually.
- **Linux (beta).** GTK4 and libadwaita, with the vault, hosts, SSH and local terminals, Keychain, and Snippets.
- **Dashboard.** CPU, RAM, disk, load, uptime, and network for every server over SSH, with no agent.
  - Warnings at 75% and 90%, offline servers retried automatically
  - Filters, search, and Split & broadcast straight from the cards
- **Server notifications** when a server goes down, recovers, or passes 90% resource use. (macOS, Windows)
- **Run a command on many servers** in parallel, with output, exit code, and duration per server.
- **Server Admin.** Processes, systemd services, cron, and logs on one page.
- **Database backup and restore** for MySQL, MariaDB, PostgreSQL, MongoDB, and SQLite, scheduled and optionally uploaded to Google Drive.
- **Docker.** Containers, Compose, images, volumes, and networks on this computer or on a server over SSH.
- **Split & broadcast.** Two to four terminals side by side, with input that can go to every pane.

## [0.4.0] — 2026-11-20

### New
- **Local Server.** Apache or Nginx + PHP 8.4, MySQL 8.4, PostgreSQL 17, and MongoDB 8 on your own computer, on `127.0.0.1` only.
- **Teams.** Share hosts with coworkers by email, end-to-end encrypted in the admin's Google Drive.
- **SFTP editor.** Edit text files on the server, or open them in another app and upload on save.

### Changed
- Google sign-in requests the `drive.file` scope for Teams. The privacy policy was updated.

### Fixed
- The SFTP editor showed only the first line of a file. (Windows)

## [0.3.0] — 2026-11-20

### New
- **Server info.** Specs and live CPU, RAM, and network charts from an SSH tab (⇧⌘I / Ctrl+Shift+I).

### Changed
- Windows builds use the .NET 9 SDK.

## [0.2.0] — 2026-11-20

### New
- **Windows version** (WinUI 3), with a per-user installer for x64 and ARM64.
- **SOCKS5 and HTTP proxy** per host.
- **Database.** Table tree, paging, structure, and per-column search.
- **Local terminal.** zsh on Mac; PowerShell, CMD, or WSL on Windows.
- **Command autocomplete** from history, snippets, and common commands.
- SSH agent on Windows (OpenSSH agent and Pageant).

### Fixed
- Blurry display on high-DPI screens. (Windows)
- Clearer error messages. (macOS)

## [0.1.0] — 2026-11-20

First release (macOS).

### New
- Encrypted vault (Argon2id + XChaCha20-Poly1305) with Touch ID
- Hosts with groups, tags, and colors
- SSH terminal with password, SSH key, agent, and jump host
- Two-pane SFTP
- Keychain, port forwarding, snippets, known hosts, and logs
- Database client: MySQL, PostgreSQL, SQL Server, SQLite, Redis, MongoDB, ClickHouse, and more
- Google Drive sync

[Unreleased]: https://github.com/masadjie/djie-shell/compare/v0.5.8...main
[0.5.8]: https://github.com/masadjie/djie-shell/releases/tag/v0.5.8
[0.5.7]: https://github.com/masadjie/djie-shell/releases/tag/v0.5.7
[0.5.6]: https://github.com/masadjie/djie-shell/releases/tag/v0.5.6
[0.5.5]: https://github.com/masadjie/djie-shell/releases/tag/v0.5.5
[0.5.4]: https://github.com/masadjie/djie-shell/releases/tag/v0.5.4
[0.5.3]: https://github.com/masadjie/djie-shell/releases/tag/v0.5.3
[0.5.2]: https://github.com/masadjie/djie-shell/releases/tag/v0.5.2
[0.5.1]: https://github.com/masadjie/djie-shell/releases/tag/v0.5.1
[0.5.0]: https://github.com/masadjie/djie-shell/releases/tag/v0.5.0
[0.4.0]: https://github.com/masadjie/djie-shell/releases/tag/v0.4.0
[0.3.0]: https://github.com/masadjie/djie-shell/releases/tag/v0.3.0
[0.2.0]: https://github.com/masadjie/djie-shell/releases/tag/v0.2.0
[0.1.0]: https://github.com/masadjie/djie-shell/tree/v0.1.0

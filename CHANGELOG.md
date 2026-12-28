# Changelog

Semua perubahan penting di Djie Shell. Format mengikuti [Keep a Changelog](https://keepachangelog.com/id-ID/1.1.0/), versi mengikuti [Semantic Versioning](https://semver.org/lang/id/).

Versi bahasa Inggris: [CHANGELOG.en.md](CHANGELOG.en.md) · Download versi terbaru: [Releases](https://github.com/masadjie/djie-shell/releases/latest) · Website: [masadjie.github.io/djie-shell](https://masadjie.github.io/djie-shell/)

---

## [Unreleased]

## [0.5.11] — 2026-12-28

### Diperbaiki
- Menyimpan file di `nano` tidak lagi gagal saat Enter ditekan ketika Ctrl belum dilepas, misalnya setelah Ctrl+O. Sebelumnya Enter itu tidak terkirim ke server. Ctrl+Backspace dan Ctrl+/ di terminal juga berfungsi. (macOS)

## [0.5.10] — 2026-12-27

### Baru
- **Widget desktop.** Lihat trafik, CPU, RAM, dan disk server langsung dari desktop atau Notification Center. Widget Server menampilkan satu server pilihan, widget Semua server mengurutkan yang bermasalah ke atas. Klik kanan desktop → Edit Widgets → Djie Shell untuk memasang. Selama widget terpasang dan app berjalan, server dipantau di latar belakang. Widget hanya menerima nama server dan angka pemakaian. (macOS)
- **Atur jeda refresh server.** Pilih 2, 5, 10, 30, atau 60 detik di Dashboard. Jeda lebih lama lebih ringan. (macOS)

### Diperbaiki
- App tidak lagi memakai CPU terus-menerus karena animasi logo di sidebar. (macOS)

## [0.5.9] — 2026-12-18

### Baru
- **Kelola grup host.** Arahkan kursor ke judul grup di halaman Hosts (atau klik kanan) untuk mengganti nama atau menghapus grup. Mengganti nama ke nama grup lain akan menggabungkan keduanya setelah dikonfirmasi. Menghapus grup tidak menghapus host di dalamnya, host hanya pindah ke HOSTS. Klik kanan host → Pindah ke grup untuk memindahkan host. Field Grup di form host menyarankan grup yang sudah ada agar tidak ada grup dobel karena salah ketik. Kontribusi [@dimasardnsyh](https://github.com/dimasardnsyh) ([#16](https://github.com/masadjie/djie-shell/pull/16)). (macOS, Windows, Linux)
- **Buka/tutup grup.** Klik judul grup di halaman Hosts untuk menutup atau membuka daftar host di bawahnya, termasuk bagian HOSTS. Menu grup punya Buka semua grup dan Tutup semua grup. Statusnya diingat per perangkat. Saat mencari, grup yang berisi hasil selalu terbuka. Kontribusi [@dimasardnsyh](https://github.com/dimasardnsyh) ([#16](https://github.com/masadjie/djie-shell/pull/16)). (macOS, Windows, Linux)

## [0.5.8] — 2026-12-14

### Baru
- **Identitas login.** Simpan username beserta password atau SSH key sekali di Keychain → Identitas, lalu pakai untuk banyak host. Perubahan pada identitas langsung berlaku di semua host yang memakainya, termasuk di perangkat lain lewat sync. Usulan [@arifjsn](https://github.com/arifjsn) ([#15](https://github.com/masadjie/djie-shell/issues/15)). (macOS, Windows, Linux)
- **Workspace terminal.** Gabungkan beberapa sesi SSH dan terminal lokal dalam satu tab berpanel. Panel bisa dibagi ke kanan atau ke bawah, diubah ukurannya, atau diatur lewat preset tata letak. (Windows)
- **Docking.** Seret tab ke tepi panel untuk membagi, atau ke tengah untuk menukar isinya. Sesi tetap tersambung saat dipindah. (Windows)
- **Pintasan workspace.** Ctrl+Shift+D dan Ctrl+Shift+E membagi panel, Alt+panah berpindah fokus, Ctrl+Shift+Enter memaksimalkan, Ctrl+Shift+W menutup panel. (Windows)
- **Broadcast per panel.** Kirim input ke semua panel atau hanya panel terpilih. Perintah berisiko seperti `rm -rf` dan `shutdown` meminta konfirmasi lebih dulu. (Windows)
- **Simpan workspace.** Tata letak dan host tiap panel bisa disimpan lalu dibuka lagi dari menu +. Password dan isi terminal tidak ikut disimpan. (Windows)
- **Banyak hasil query.** Setiap perintah dalam satu eksekusi SQL menampilkan hasilnya sendiri, bertumpuk atau dalam tab, dengan ekspor CSV per hasil. (macOS, Windows, Linux, iOS)
- **Folder objek ala SSMS.** Pohon database dikelompokkan menjadi Tables, Views, Programmability, Types, dan Sequences beserta jumlahnya. Klik kanan untuk melihat definisi atau membuat skrip SELECT dan EXEC. (macOS, Windows, Linux)
- **Saran kolom setelah WHERE**, lengkap dengan tipe datanya. (macOS, Windows, Linux, iOS)
- **Tab database.** Koneksi database dibuka sebagai tab di samping tab terminal. (macOS, Windows, Linux)
- **Grid hasil.** Lebar kolom bisa diubah, dan blok sel bisa disalin dengan ⌘C / Ctrl+C. (macOS, Windows, Linux, iOS)

### Diubah
- Split pada tab kini membuat Workspace, jadi tidak lagi terbatas 4 panel. Split & broadcast dari Dashboard mendukung hingga 9 server. (Windows)
- Tinggi editor SQL menyesuaikan isinya. Run menjalankan teks yang dipilih, atau seluruh editor bila tidak ada yang dipilih. (macOS, Windows, Linux, iOS)
- Klik sel hasil hanya memilih sel, tidak lagi langsung menyalin. (Windows)

### Diperbaiki
- Query lebih dari satu baris tidak lagi terpotong setelah menekan F5. (Windows)
- Kolom tanggal SQL Server (`datetime`, `date`, `time`, `datetimeoffset`) tampil dengan format yang sama seperti SSMS. (macOS, Windows, Linux, iOS)
- Membuka database atau folder objek tidak lagi memuat ulang seluruh halaman. (Windows)
- Grid dengan banyak baris lebih ringan. (Windows)

## [0.5.7] — 2026-12-09

### Baru
- **Menu pada tombol +.** Tombol + di bar tab menampilkan daftar host dengan pencarian, beserta pilihan shell lokal. ⇧⌘T / Ctrl+Shift+T tetap langsung membuka terminal lokal. Kontribusi [@dimasardnsyh](https://github.com/dimasardnsyh) ([#12](https://github.com/masadjie/djie-shell/pull/12)). (macOS, Windows, Linux)

### Diperbaiki
- Link di terminal terbuka di browser dan bisa disalin lewat klik kanan; sebelumnya membuka halaman kosong. Kontribusi [@dimasardnsyh](https://github.com/dimasardnsyh) ([#6](https://github.com/masadjie/djie-shell/issues/6), [#12](https://github.com/masadjie/djie-shell/pull/12)). (Windows)
- Dashboard tetap responsif dengan ratusan server. Koneksi dibatasi 8 sekaligus dan pembaruan layar lebih hemat ([#7](https://github.com/masadjie/djie-shell/issues/7)). (macOS, Windows, Linux)

## [0.5.6] — 2026-12-06

### Diperbaiki
- Menghapus host, snippet, port forwarding, koneksi database, atau file backup selalu meminta konfirmasi. (macOS, Windows, Linux)
- Versi Linux tidak lagi berlabel beta.

## [0.5.5] — 2026-12-06

### Baru
- **Target database di tab SQL.** Pemilih database di atas editor untuk SQL Server, MySQL, dan MariaDB. Target mengikuti tabel di query, `USE db`, dan nama lengkap `db.schema.tabel`. Query yang mengubah data tidak pernah dipindah otomatis dan selalu meminta konfirmasi. Ide dan implementasi awal oleh [@dimasardnsyh](https://github.com/dimasardnsyh) ([#4](https://github.com/masadjie/djie-shell/issues/4), [#5](https://github.com/masadjie/djie-shell/pull/5)). (macOS, Windows, Linux)
- **Saran tabel lintas database.** Autocomplete nama tabel mencari di semua database yang bisa diakses, lengkap dengan jumlah baris. (macOS, Windows, Linux)
- **Halaman Tentang baru**, termasuk aplikasi Djie lainnya. (macOS, Windows, Linux)
- **Buat SSH key dari editor host.** Buat key Ed25519 atau impor key tanpa meninggalkan form host. (macOS, Windows, Linux)
- **Linux setara macOS dan Windows.** Dashboard, Info Server, Kelola Server, SFTP, Database, Docker, split & broadcast, Port Forwarding, Tim, sync Google Drive, impor host, dan riwayat versi kini tersedia di Linux.
- **Pengaturan di Linux.** Tema, bahasa, tema dan ukuran font terminal, autocomplete, kunci otomatis, dan pembaruan dalam satu halaman (Ctrl+,).
- **Tema Elegan di Linux.**
- **Server Lokal di Linux.** Nginx + PHP, MySQL, PostgreSQL, dan MongoDB untuk x86_64 dan aarch64.
- **Halaman Akun di Linux.**
- **Pembaruan otomatis di Linux.** Versi AppImage mengunduh dan memasang pembaruan sendiri.
- Ikon prompt Oh My Posh dan Starship tampil benar di terminal Linux.

### Diperbaiki
- Halaman Docker tidak lagi membuat jendela kosong saat Docker belum berjalan, dan tersambung otomatis begitu Docker siap. Dilaporkan oleh [@PurwadiPw](https://github.com/PurwadiPw) ([#3](https://github.com/masadjie/djie-shell/issues/3)). (macOS)
- PostgreSQL di Server Lokal langsung berhenti tanpa menunggu koneksi yang masih terbuka. (macOS, Linux)

## [0.5.4] — 2026-12-03

### Baru
- **Halaman Pengaturan** (⌘, / Ctrl+,). Tema, bahasa, tema dan ukuran font terminal, autocomplete, Touch ID / Windows Hello, kunci otomatis, dan pembaruan. (macOS, Windows)
- **Tema Elegan**, di samping Tenang dan Aurora. (macOS, Windows)
- **Tema Tenang** sebagai tampilan bawaan. Tampilan sebelumnya tetap tersedia sebagai Aurora. (macOS, Windows)
- **Buka otomatis.** Kunci vault disimpan di Keychain macOS atau Credential Manager Windows, dengan pilihan kunci otomatis. (macOS, Windows)
- **Pembaruan otomatis di Windows.** Installer diunduh dan dipasang langsung dari app ([#1](https://github.com/masadjie/djie-shell/issues/1)).
- **Salin-tempel ala PuTTY di Windows.** Teks yang diblok langsung tersalin, klik kanan menempel ([#2](https://github.com/masadjie/djie-shell/issues/2)).
- **Riwayat versi** di halaman Tentang. (macOS, Windows)
- **Impor CSV format Termius**, termasuk grup, tag, dan password.

### Diubah
- Sidebar dikelompokkan per kategori yang bisa dilipat. (macOS, Windows)
- Daftar container Docker berkolom: status, port, CPU, dan memori. (macOS, Windows)
- Donasi lewat [Saweria](https://saweria.co/adjiedotapk) dengan QRIS, GoPay, OVO, DANA, atau LinkAja.

### Diperbaiki
- Pembaruan di Windows mengunduh installer sesuai arsitektur PC ([#1](https://github.com/masadjie/djie-shell/issues/1)).
- Fitur berbasis SSH bisa masuk ke server yang memakai Tailscale SSH. (macOS, Windows, Linux, iOS)
- Tombol Start, Stop, dan Restart container Docker bisa diklik lagi. (macOS, Windows)

## [0.5.3] — 2026-12-01

### Baru
- **Impor host** dari PuTTY, WinSCP, MobaXterm, `~/.ssh/config`, atau CSV, dengan pratinjau sebelum disimpan. Grup, private key, password WinSCP, dan ProxyJump ikut diimpor. (macOS, Windows)

## [0.5.2] — 2026-11-26

### Baru
- **Isi password sudo.** Saat terminal meminta password sudo, password host yang tersimpan bisa diisi dengan Tab. Tidak pernah terisi otomatis dan tidak ikut broadcast. (macOS, Windows)

## [0.5.1] — 2026-11-23

### Diperbaiki
- Ikon prompt Oh My Posh, Starship, dan Powerlevel tidak lagi tampil sebagai kotak. (macOS, Windows)
- Admin tim tidak lagi berubah menjadi anggota setelah berganti akun Google. (macOS, Windows)
- Waktu sinkron tim mengikuti bahasa app. (macOS)
- Broadcast tidak lagi meneruskan balasan otomatis terminal ke panel lain. (macOS, Windows)

## [0.5.0] — 2026-11-21

### Baru
- **Bahasa Indonesia dan English**, mengikuti bahasa sistem atau dipilih manual.
- **Linux (beta).** GTK4 dan libadwaita, dengan vault, host, terminal SSH dan lokal, Keychain, serta Snippets.
- **Dashboard.** CPU, RAM, disk, load, uptime, dan jaringan semua server lewat SSH, tanpa agen.
  - Peringatan di 75% dan 90%, server offline dicoba ulang otomatis
  - Filter, pencarian, dan Split & broadcast langsung dari kartu
- **Notifikasi server** saat server mati, pulih, atau pemakaian sumber daya melewati 90%. (macOS, Windows)
- **Jalankan perintah di banyak server** secara paralel, dengan output, exit code, dan durasi per server.
- **Kelola Server.** Proses, service systemd, cron, dan log dalam satu halaman.
- **Backup dan restore database** untuk MySQL, MariaDB, PostgreSQL, MongoDB, dan SQLite, terjadwal dan bisa diunggah ke Google Drive.
- **Docker.** Container, Compose, image, volume, dan network di komputer ini atau di server lewat SSH.
- **Split & broadcast.** Dua sampai empat terminal berdampingan, dengan input yang bisa dikirim ke semua panel.

## [0.4.0] — 2026-11-20

### Baru
- **Server Lokal.** Apache atau Nginx + PHP 8.4, MySQL 8.4, PostgreSQL 17, dan MongoDB 8 di komputer sendiri, hanya di `127.0.0.1`.
- **Tim.** Bagikan host ke rekan kerja lewat email, terenkripsi end-to-end di Google Drive admin.
- **Editor SFTP.** Edit file teks di server, atau buka dengan app lain dan upload otomatis saat disimpan.

### Diubah
- Login Google meminta izin `drive.file` untuk fitur Tim. Kebijakan privasi diperbarui.

### Diperbaiki
- Editor SFTP hanya menampilkan baris pertama file. (Windows)

## [0.3.0] — 2026-11-20

### Baru
- **Info server.** Spesifikasi dan grafik live CPU, RAM, dan jaringan dari tab SSH (⇧⌘I / Ctrl+Shift+I).

### Diubah
- Build Windows memakai .NET 9 SDK.

## [0.2.0] — 2026-11-20

### Baru
- **Versi Windows** (WinUI 3), dengan installer per user untuk x64 dan ARM64.
- **Proxy SOCKS5 dan HTTP** per host.
- **Database.** Pohon tabel, paging, struktur, dan pencarian per kolom.
- **Terminal lokal.** zsh di Mac; PowerShell, CMD, atau WSL di Windows.
- **Autocomplete perintah** dari riwayat, snippet, dan perintah umum.
- SSH agent di Windows (OpenSSH agent dan Pageant).

### Diperbaiki
- Tampilan buram di layar skala tinggi. (Windows)
- Pesan error lebih jelas. (macOS)

## [0.1.0] — 2026-11-20

Rilis pertama (macOS).

### Baru
- Vault terenkripsi (Argon2id + XChaCha20-Poly1305) dengan Touch ID
- Host dengan grup, tag, dan warna
- Terminal SSH dengan password, SSH key, agent, dan jump host
- SFTP dua panel
- Keychain, port forwarding, snippets, known hosts, dan log
- Klien database: MySQL, PostgreSQL, SQL Server, SQLite, Redis, MongoDB, ClickHouse, dan lainnya
- Sync lewat Google Drive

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

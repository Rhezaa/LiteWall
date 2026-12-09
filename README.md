<p align="center">
  <img src="docs/icon.png" width="96" alt="LiteWall">
</p>

<h1 align="center">LiteWall</h1>

<p align="center">
  <b>Wallpaper hidup super ringan untuk Windows.</b><br>
  Jadikan aplikasi <code>.exe</code> atau halaman web Anda sendiri sebagai wallpaper interaktif di belakang ikon desktop.
</p>

<p align="center">
  <img alt="Windows 10 | 11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows">
  <img alt=".NET Framework 4" src="https://img.shields.io/badge/.NET%20Framework-4.x-512BD4">
  <img alt="Tanpa dependensi" src="https://img.shields.io/badge/dependensi-0-success">
  <img alt="Ukuran" src="https://img.shields.io/badge/ukuran-%3C100%20KB-informational">
  <img alt="Lisensi MIT" src="https://img.shields.io/badge/lisensi-MIT-green">
</p>

> **English:** LiteWall is a tiny live-wallpaper host for Windows 10/11, a lightweight alternative to Lively
> Wallpaper. It puts your own `.exe` or any web page / local HTML file behind the desktop icons. Mouse, scroll and
> keyboard input are forwarded, so web dashboards stay fully usable. The whole wallpaper pauses automatically when
> it is hidden. It is written in plain C# + Win32 and uses about 5–15 MB of RAM, plus whatever the wallpaper
> itself needs.

---

## Kenapa LiteWall?

Aplikasi wallpaper hidup biasanya membawa banyak hal: galeri, editor, pemutar video, dan mesin web bawaan. Hasilnya
bisa memakan ratusan MB RAM bahkan sebelum wallpaper-nya berjalan. LiteWall hanya melakukan satu hal: **menempelkan
aplikasi atau halaman web milik Anda ke desktop**, lalu menjaganya tetap hemat.

| | LiteWall |
|---|---|
| Ukuran program | < 100 KB, satu file exe |
| RAM LiteWall sendiri | ± 5–15 MB |
| Dependensi | Tidak ada. Memakai .NET Framework 4 dan Microsoft Edge bawaan Windows. |
| Saat wallpaper tertutup jendela lain | Seluruh proses wallpaper dibekukan (CPU/GPU 0%) |
| Hak admin | Tidak perlu |

## Fitur

- 🖥️ **Wallpaper dari aplikasi `.exe`**: Unity, Godot, C++, Python, Electron, dan sebagainya.
- 🌐 **Wallpaper dari URL atau file `.html` lokal**: dashboard pribadi, jam, to-do, visualisasi, dan sejenisnya.
  Halaman ditampilkan lewat Microsoft Edge mode aplikasi dengan profil terpisah, tanpa bingkai judul.
- 🖱️ **Interaktif**: klik, seret, gulir, dan ketik langsung di wallpaper.
  - Klik kanan tetap membuka menu desktop Windows.
  - Ikon desktop tetap bisa diklik.
- ⏸️ **Jeda otomatis**: saat ada aplikasi fullscreen/maximized, saat aplikasi lain aktif, saat memakai baterai,
  atau saat layar terkunci. Proses dibekukan sepenuhnya, bukan hanya diperlambat.
- 🧹 **Tidak meninggalkan proses**: semua proses wallpaper diikat ke Job Object. Jika LiteWall ditutup atau crash,
  aplikasi dan browser wallpaper ikut tertutup.
- 🖥️🖥️ **Multi-monitor**: monitor utama saja, atau dibentangkan ke semua monitor.
- 🔁 **Pulih otomatis**: wallpaper dipasang ulang jika Explorer di-restart atau resolusi layar berubah.
- 📦 **Installer satu file**: per pengguna, tanpa admin, lengkap dengan uninstaller. Tersedia juga versi portable.
- 🪟 **Mendukung Windows 11 24H2 ke atas**, yang memakai cara baru untuk menggambar desktop (detail teknis di bawah).

## Unduh & pasang

Ambil file terbaru dari halaman **[Releases](../../releases)**:

| File | Keterangan |
|---|---|
| `LiteWall-Setup.exe` | Installer (disarankan). Klik dua kali, lalu ikuti pertanyaannya. |
| `LiteWall-Portable.zip` | Tanpa instal. Ekstrak di mana saja, lalu jalankan `LiteWall.exe`. |

- Installer memasang ke `%LOCALAPPDATA%\Programs\LiteWall` dan membuat shortcut di menu Start.
- LiteWall terdaftar di *Settings → Apps → Installed apps*, tempat Anda bisa menghapusnya.
- Menjalankan Setup lagi berarti memperbarui program; pengaturan tetap tersimpan.
- Pemasangan tanpa pertanyaan: `LiteWall-Setup.exe /S`.

> File belum ditandatangani secara digital, jadi Windows SmartScreen mungkin menampilkan
> *"Windows protected your PC"*. Klik **More info → Run anyway**.

**Kebutuhan:** Windows 10 atau 11 dengan .NET Framework 4.x dan Microsoft Edge. Keduanya sudah ada di Windows
10/11.

## Cara pakai

1. Jalankan LiteWall. Ikonnya muncul di **system tray** (pojok kanan bawah).
2. Klik ikon itu, lalu pilih:
   - **Buka URL...**: tempel alamat web. Jika ada URL di clipboard, kolomnya langsung terisi.
   - **Pilih aplikasi / file HTML...**: pilih file `.exe`, `.html`, atau `.htm`.
3. Selesai. Wallpaper tampil di belakang ikon desktop.

Menu tray lainnya:

| Menu | Fungsi |
|---|---|
| Terakhir dipakai | Berganti wallpaper dengan cepat (10 terakhir) |
| Jeda / Muat ulang / Hentikan wallpaper | Kendali manual |
| Interaktif (bisa diklik & diketik) | Teruskan input ke wallpaper (aktif secara default) |
| Tampilan | Monitor utama saja, atau dibentangkan ke semua monitor |
| Jeda otomatis | Saat fullscreen/maximized (default), saat aplikasi lain aktif (paling hemat), saat baterai |
| Jalankan saat Windows mulai | Autostart |
| Buka file konfigurasi | Membuka `LiteWall.ini` |

### Command line

```bat
LiteWall.exe "https://contoh.com/dashboard"
LiteWall.exe "D:\Wallpapers\Aplikasiku.exe" --argumen-untuk-aplikasi
LiteWall.exe --diag
```

`--diag` menulis `LiteWall-diag.txt`, berisi struktur desktop dan daftar jendela yang dianggap menutupi layar.

### Mode interaktif

Saat desktop terlihat:

- **Klik, seret, dan klik tengah** di area desktop yang kosong diteruskan ke wallpaper.
- **Roda mouse** menggulir bagian halaman yang ada di bawah kursor.
- **Mengetik:** setelah Anda mengklik wallpaper, misalnya sebuah kolom teks, ketikan masuk ke wallpaper. Ini
  berlaku untuk huruf, Enter, Backspace, panah, Ctrl+A, dan Ctrl+V. Ketikan kembali ke aplikasi lain begitu Anda
  mengklik jendela lain atau menekan Alt+Tab.
- **Klik kanan** di area kosong membuka menu desktop Windows.
- Tombol Windows, Alt+Tab, Ctrl+Shift+Esc, dan tombol media tidak diganggu.

Batasan:
- Wallpaper yang sedang dijeda tidak menerima input.
- Bentuk kursor tidak berubah menjadi tangan atau I-beam.

### Konfigurasi (`LiteWall.ini`)

File ini disimpan di samping `LiteWall.exe`.

| Kunci | Nilai | Keterangan |
|---|---|---|
| `app` | path `.exe` / URL | Wallpaper yang sedang dipakai |
| `args` | teks | Argumen tambahan untuk aplikasi atau browser |
| `browser` | path exe | Browser Chromium lain (Chrome, Brave). Kosong = Microsoft Edge |
| `span` | `0` / `1` | `1` = bentangkan ke semua monitor |
| `autopause` | `0` / `1` / `2` | `0` mati, `1` saat fullscreen/maximized, `2` saat aplikasi lain aktif |
| `battery` | `0` / `1` | Jeda saat memakai baterai |
| `interactive` | `0` / `1` | Teruskan mouse & keyboard ke wallpaper |

Setelah mengedit file ini, pilih **Muat ulang** di menu tray.

## Tentang pemakaian RAM

- **LiteWall sendiri** memakai sekitar 5–15 MB.
- **Wallpaper `.exe`** memakai RAM sebanyak kebutuhan aplikasi itu sendiri. LiteWall menjalankannya dengan
  prioritas *Below Normal*.
- **Wallpaper web** membutuhkan mesin browser. Edge memakai sekitar 200–250 MB untuk satu halaman sederhana,
  terbagi di beberapa proses. Edge dijalankan tanpa ekstensi, sinkronisasi, terjemahan, atau sidebar. Halaman
  dengan video atau 3D akan memakai lebih banyak.
- **Saat dijeda**, semua proses wallpaper dibekukan, sehingga CPU dan GPU 0%.

## Build dari source

Tidak perlu Visual Studio. Compiler C# (`csc.exe`) sudah ada di setiap Windows:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

Hasil build:

| Output | Isi |
|---|---|
| `bin\LiteWall.exe` | Program (siap dicoba) |
| `bin\demo\DemoWallpaper.exe` | Contoh wallpaper Win32 (gradasi + jam) |
| `dist\LiteWall-Setup.exe` | Installer satu file |
| `dist\LiteWall-Portable.zip` | Versi portable |

### Struktur proyek

```
src/
  LiteWall.cs        program utama: tray, konfigurasi, menempel ke desktop, jeda otomatis
  Interact.cs        mode interaktif: hook mouse & keyboard, meneruskan input, menu klik kanan
  Cdp.cs             klien DevTools Protocol mini (roda mouse untuk wallpaper web)
  Setup.cs           installer & uninstaller
  DemoWallpaper.cs   contoh wallpaper
  app.manifest       DPI-aware (PerMonitorV2), common controls v6
  LiteWall.ico       ikon aplikasi (dibuat oleh tools/make-icon.ps1)
tools/make-icon.ps1  pembuat ikon
build.ps1            build semua + installer + zip portable
```

## Cara kerja (catatan teknis)

**Menempel ke desktop.** LiteWall meminta Explorer membuat lapisan `WorkerW` (pesan `0x052C` ke `Progman`), lalu
menjadikan jendela wallpaper sebagai child window di belakang ikon desktop.

**Windows 11 24H2 ke atas.** Pada build ini, desktop mengatur lapisannya secara berbeda:
- `Progman` berisi `SHELLDLL_DefView` (ikon), lalu wallpaper, lalu `WorkerW` (gambar wallpaper statis).
- Hanya child window **layered** yang digambar.
- Jendela yang sudah seukuran layar saat ditempel tidak akan tampil. Karena itu LiteWall memperkecil jendela dulu,
  menempelkannya, lalu membesarkannya kembali.

**Input.**
- Klik di desktop diterima `Progman`, bukan wallpaper. LiteWall memakai *low-level hook*, hanya selama wallpaper
  tampil dan tidak dijeda, lalu meneruskan pesan mouse dan keyboard ke jendela wallpaper.
- Chromium menolak pesan roda mouse dari proses lain. Karena itu roda mouse untuk wallpaper web dikirim lewat
  DevTools Protocol. Edge dijalankan dengan `--remote-debugging-port=0`: port acak yang hanya terbuka di
  `127.0.0.1`, khusus profil LiteWall.
- Menu klik kanan dimunculkan dengan mengirim `WM_CONTEXTMENU` ke `SHELLDLL_DefView`.

**Jeda.** Seluruh pohon proses wallpaper dibekukan dengan `NtSuspendProcess`, lalu dilanjutkan dengan
`NtResumeProcess`.

## Batasan yang diketahui

- Aplikasi **WinForms (.NET Framework)** tidak tampil di lapisan desktop pada Windows 11 24H2 ke atas. Aplikasi
  Win32, DirectX, OpenGL, browser, dan Electron tampil normal.
- Jika `.exe` Anda adalah launcher, LiteWall otomatis mencari jendela milik proses turunannya.
- Halaman di `localhost` / `127.0.0.1` hanya tersedia selama server lokalnya berjalan.
- Jika memakai Lively Wallpaper atau aplikasi wallpaper lain, tutup dulu sebelum menjalankan LiteWall.

## Masalah?

- Error dicatat di `LiteWall-error.log`, di samping `LiteWall.exe`.
- Untuk log rinci, set variabel lingkungan `LITEWALL_TRACE=1` sebelum menjalankan LiteWall. Log ditulis ke
  `LiteWall-trace.txt`.
- `LiteWall.exe --diag` membantu melihat struktur desktop di komputer Anda.

## Lisensi

[MIT](LICENSE) © 2026 Rhezaa

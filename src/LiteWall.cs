// LiteWall - host wallpaper super ringan untuk Windows.
// Menjalankan aplikasi (.exe) milik Anda sendiri dan menempelkannya di belakang ikon desktop.
// Ditulis murni dengan Win32 API (tanpa WinForms/WPF) agar pemakaian RAM sekecil mungkin.
// Kompatibel dengan compiler C# bawaan Windows (.NET Framework 4, C# 5).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("LiteWall")]
[assembly: System.Reflection.AssemblyProduct("LiteWall")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

static partial class LiteWall
{
    const string AppName = "LiteWall";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    // ---------------- Konfigurasi ----------------
    static string iniPath;
    static string exePath;
    static string appPath = "";
    static string appArgs = "";
    static bool span = false;          // true = bentangkan ke semua monitor
    static int autoPause = 1;          // 0 = mati, 1 = saat fullscreen/maximized, 2 = saat aplikasi lain aktif
    static bool pauseOnBattery = true;
    static string browserPath = "";    // kosong = Microsoft Edge (otomatis)
    static List<string[]> recent = new List<string[]>(); // {path atau URL, args}

    // ---------------- Status ----------------
    static IntPtr hwnd;
    static WndProcDelegate wndProcRef;
    static uint msgTaskbarCreated;
    static IntPtr trayIcon;
    static Process proc;
    static IntPtr wallHwnd = IntPtr.Zero;
    static bool paused, manualPause, locked;
    static int findTries, reposLeft, graceUntil, embedTries;
    static List<int> suspendedPids = new List<int>();
    static List<int> ownPids = new List<int>();

    const uint WM_TRAY = 0x8001;
    const int TIMER_WATCH = 1, TIMER_FIND = 2, TIMER_RESTART = 3, TIMER_REPOS = 4, TIMER_EMBED = 5;

    const int CMD_CHOOSE = 1, CMD_URL = 5, CMD_PAUSE = 2, CMD_RELOAD = 3, CMD_STOP = 4,
              CMD_PRIMARY = 10, CMD_SPAN = 11, CMD_INTERACTIVE = 12,
              CMD_AP_OFF = 20, CMD_AP_FULL = 21, CMD_AP_FOCUS = 22, CMD_BATTERY = 23,
              CMD_STARTUP = 30, CMD_EDITINI = 31, CMD_CLEARRECENT = 32,
              CMD_EXIT = 99, CMD_RECENT = 100;

    [STAThread]
    static int Main(string[] args)
    {
        exePath = Process.GetCurrentProcess().MainModule.FileName;
        iniPath = Path.Combine(Path.GetDirectoryName(exePath), "LiteWall.ini");
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }

        if (args.Length > 0 && args[0].Equals("--diag", StringComparison.OrdinalIgnoreCase))
        {
            LoadConfig();
            WriteDiag();
            return 0;
        }

        bool created;
        using (Mutex mutex = new Mutex(true, "Local\\LiteWall_SingleInstance", out created))
        {
            if (!created)
            {
                MessageBoxW(IntPtr.Zero, "LiteWall sudah berjalan.\nLihat ikonnya di system tray (pojok kanan bawah).", AppName, 0x40);
                return 0;
            }

            LoadConfig();
            if (args.Length > 0)
            {
                appPath = IsUrl(args[0]) ? args[0] : Path.GetFullPath(args[0]);
                appArgs = JoinArgs(args, 1);
                AddRecent(appPath, appArgs);
                SaveConfig();
            }

            CreateMainWindow();
            AddTrayIcon();
            WTSRegisterSessionNotification(hwnd, 0);
            SetTimer(hwnd, (IntPtr)TIMER_WATCH, 1000, IntPtr.Zero);

            if (appPath.Length > 0) StartWallpaper();
            else ShowBalloon(AppName, "Klik ikon LiteWall di tray lalu pilih \"Pilih aplikasi...\"");

            TrimMemory();

            MSG msg;
            while (GetMessageW(out msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }

            StopWallpaper(true);
            RemoveTrayIcon();
            GC.KeepAlive(mutex);
        }
        return 0;
    }

    // =====================================================================
    //  Konfigurasi (file LiteWall.ini di samping exe)
    // =====================================================================
    static void LoadConfig()
    {
        recent.Clear();
        if (!File.Exists(iniPath)) return;
        foreach (string raw in File.ReadAllLines(iniPath))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == ';' || line[0] == '#' || line[0] == '[') continue;
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string k = line.Substring(0, eq).Trim().ToLowerInvariant();
            string v = line.Substring(eq + 1).Trim();
            switch (k)
            {
                case "app": appPath = v; break;
                case "args": appArgs = v; break;
                case "span": span = v == "1"; break;
                case "autopause": int.TryParse(v, out autoPause); break;
                case "battery": pauseOnBattery = v == "1"; break;
                case "browser": browserPath = v; break;
                case "interactive": interactive = v != "0"; break;
                case "recent":
                    {
                        int bar = v.IndexOf('|');
                        string p = bar < 0 ? v : v.Substring(0, bar);
                        string a = bar < 0 ? "" : v.Substring(bar + 1);
                        if (p.Length > 0) recent.Add(new string[] { p, a });
                        break;
                    }
            }
        }
    }

    static void SaveConfig()
    {
        StringBuilder sb = new StringBuilder();
        sb.AppendLine("[LiteWall]");
        sb.AppendLine("; app       = aplikasi (.exe) atau URL (https://...) yang sedang dipakai (kosong = tidak ada)");
        sb.AppendLine("; args      = argumen tambahan untuk aplikasi/browser itu");
        sb.AppendLine("; browser   = path browser Chromium untuk URL (kosong = Microsoft Edge)");
        sb.AppendLine("; span      = 0 monitor utama saja, 1 bentangkan ke semua monitor");
        sb.AppendLine("; autopause = 0 mati, 1 saat ada aplikasi fullscreen/maximized, 2 saat aplikasi lain aktif");
        sb.AppendLine("; battery   = 1 jeda saat memakai baterai");
        sb.AppendLine("; interactive = 1 klik/ketik di desktop diteruskan ke wallpaper, 0 wallpaper hanya tampilan");
        sb.AppendLine("app=" + appPath);
        sb.AppendLine("args=" + appArgs);
        sb.AppendLine("span=" + (span ? "1" : "0"));
        sb.AppendLine("autopause=" + autoPause);
        sb.AppendLine("battery=" + (pauseOnBattery ? "1" : "0"));
        sb.AppendLine("browser=" + browserPath);
        sb.AppendLine("interactive=" + (interactive ? "1" : "0"));
        foreach (string[] r in recent) sb.AppendLine("recent=" + r[0] + "|" + r[1]);
        try { File.WriteAllText(iniPath, sb.ToString(), Encoding.UTF8); } catch { }
    }

    static void AddRecent(string path, string a)
    {
        for (int i = recent.Count - 1; i >= 0; i--)
            if (string.Equals(recent[i][0], path, StringComparison.OrdinalIgnoreCase)) recent.RemoveAt(i);
        recent.Insert(0, new string[] { path, a ?? "" });
        while (recent.Count > 10) recent.RemoveAt(recent.Count - 1);
    }

    static string JoinArgs(string[] a, int start)
    {
        StringBuilder sb = new StringBuilder();
        for (int i = start; i < a.Length; i++)
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(a[i].IndexOf(' ') >= 0 ? "\"" + a[i] + "\"" : a[i]);
        }
        return sb.ToString();
    }

    // =====================================================================
    //  Jendela tersembunyi + message loop
    // =====================================================================
    static void CreateMainWindow()
    {
        wndProcRef = WindowProc;
        WNDCLASSEX wc = new WNDCLASSEX();
        wc.cbSize = Marshal.SizeOf(typeof(WNDCLASSEX));
        wc.lpfnWndProc = Marshal.GetFunctionPointerForDelegate(wndProcRef);
        wc.hInstance = GetModuleHandleW(null);
        wc.lpszClassName = "LiteWallHost";
        RegisterClassExW(ref wc);
        hwnd = CreateWindowExW(0, "LiteWallHost", AppName, 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
        msgTaskbarCreated = RegisterWindowMessageW("TaskbarCreated");
    }

    static IntPtr WindowProc(IntPtr h, uint m, IntPtr w, IntPtr l)
    {
        try
        {
            if (m == msgTaskbarCreated && m != 0)
            {
                // Explorer di-restart: semua jendela desktop lama sudah hilang, pasang ulang.
                AddTrayIcon();
                if (appPath.Length > 0)
                {
                    StopWallpaper(false);
                    SetTimer(hwnd, (IntPtr)TIMER_RESTART, 2500, IntPtr.Zero);
                }
                return IntPtr.Zero;
            }
            switch (m)
            {
                case WM_TRAY:
                    {
                        int ev = (int)(l.ToInt64() & 0xFFFF);
                        if (ev == WM_RBUTTONUP || ev == WM_LBUTTONUP) ShowMenu();
                        return IntPtr.Zero;
                    }
                case WM_TIMER:
                    OnTimer((int)w.ToInt64());
                    return IntPtr.Zero;
                case WM_APP_WHEEL:
                case WM_APP_HWHEEL:
                    DeliverWheel(m, w, l);
                    return IntPtr.Zero;
                case WM_APP_CONTEXT:
                    ShowDesktopMenu(l);
                    return IntPtr.Zero;
                case WM_COMMAND: // perintah menu juga bisa dikirim dari skrip
                    OnCommand((int)(w.ToInt64() & 0xFFFF));
                    return IntPtr.Zero;
                case WM_DISPLAYCHANGE:
                    SetTimer(hwnd, (IntPtr)TIMER_REPOS, 1500, IntPtr.Zero);
                    return IntPtr.Zero;
                case WM_SETTINGCHANGE:
                    if (w.ToInt64() == SPI_SETWORKAREA) SetTimer(hwnd, (IntPtr)TIMER_REPOS, 1500, IntPtr.Zero);
                    break;
                case WM_WTSSESSION_CHANGE:
                    if (w.ToInt64() == WTS_SESSION_LOCK) locked = true;
                    else if (w.ToInt64() == WTS_SESSION_UNLOCK) locked = false;
                    UpdatePause();
                    return IntPtr.Zero;
                case WM_QUERYENDSESSION:
                    return (IntPtr)1;
                case WM_ENDSESSION:
                    if (w != IntPtr.Zero) { StopWallpaper(false); RemoveTrayIcon(); }
                    return IntPtr.Zero;
                case WM_DESTROY:
                    PostQuitMessage(0);
                    return IntPtr.Zero;
            }
        }
        catch (Exception ex) { LogError(ex); }
        return DefWindowProcW(h, m, w, l);
    }

    static void LogError(Exception ex)
    {
        try
        {
            string log = Path.Combine(Path.GetDirectoryName(exePath), "LiteWall-error.log");
            if (File.Exists(log) && new FileInfo(log).Length > 256 * 1024) File.Delete(log);
            File.AppendAllText(log, DateTime.Now + "  " + ex + Environment.NewLine + Environment.NewLine);
        }
        catch { }
    }

    static readonly bool tracing = Environment.GetEnvironmentVariable("LITEWALL_TRACE") == "1";
    static void Trace(string s)
    {
        if (!tracing) return;
        try { File.AppendAllText(Path.Combine(Path.GetDirectoryName(exePath), "LiteWall-trace.txt"), DateTime.Now.ToString("HH:mm:ss.fff ") + s + Environment.NewLine); } catch { }
    }

    static void OnTimer(int id)
    {
        if (id != TIMER_WATCH) Trace("timer " + id + " proc=" + (proc != null) + " wall=" + wallHwnd + " paused=" + paused);
        switch (id)
        {
            case TIMER_WATCH:
                if (proc != null)
                {
                    bool exited = true;
                    try { exited = proc.HasExited; } catch { }
                    if (exited)
                    {
                        CleanupProcess();
                        RefreshDesktop();
                        UpdateTip();
                        ShowBalloon(AppName, "Aplikasi wallpaper sudah tertutup.");
                    }
                    else if (wallHwnd != IntPtr.Zero && !IsWindow(wallHwnd))
                    {
                        // Aplikasi membuat ulang jendelanya (mis. ganti mode layar) -> cari lagi.
                        wallHwnd = IntPtr.Zero;
                        findTries = 0;
                        SetTimer(hwnd, (IntPtr)TIMER_FIND, 250, IntPtr.Zero);
                    }
                }
                UpdatePause();
                if (mouseHook != IntPtr.Zero && !IsWindow(deskView)) { RemoveHooks(); } // Explorer di-restart
                UpdateHooks();
                break;

            case TIMER_FIND:
                findTries++;
                if (proc == null) { KillTimer(hwnd, (IntPtr)TIMER_FIND); break; }
                bool gone = true;
                try { gone = proc.HasExited; } catch { }
                if (gone && IsUrl(appPath))
                {
                    try { Trace("browser keluar, kode=" + proc.ExitCode + " pemilik profil=" + BrowserProfileOwner()); } catch { }
                    // Browser menyerahkan halaman ke proses browser lain dengan profil yang sama -> ikuti proses itu.
                    int owner = BrowserProfileOwner();
                    if (owner != 0)
                    {
                        try { Process real = Process.GetProcessById(owner); proc.Dispose(); proc = real; gone = false; AddTreeToJob(owner); } catch { }
                    }
                }
                if (gone)
                {
                    KillTimer(hwnd, (IntPtr)TIMER_FIND);
                    CleanupProcess();
                    UpdateTip();
                    ShowBalloon("Aplikasi langsung keluar", "Aplikasi tertutup sebelum jendelanya muncul. Jika itu launcher, pilih exe utamanya.");
                    break;
                }
                IntPtr found = FindMainWindow(proc.Id);
                Trace("find pid=" + proc.Id + " -> " + found);
                if (found != IntPtr.Zero)
                {
                    KillTimer(hwnd, (IntPtr)TIMER_FIND);
                    wallHwnd = found;
                    AddTreeToJob(proc.Id); // proses anak yang lahir sebelum AddToJob di atas
                    // Jika jendela milik proses turunan (launcher), pantau proses itu saja.
                    uint owner;
                    GetWindowThreadProcessId(found, out owner);
                    if ((int)owner != proc.Id)
                    {
                        try { Process real = Process.GetProcessById((int)owner); proc.Dispose(); proc = real; } catch { }
                    }
                    // Windows 11 24H2+: jendela yang sedang seukuran layar penuh tidak akan digambar setelah
                    // ditempel. Perkecil dulu sebagai jendela biasa, baru ditempel sesaat kemudian.
                    if (IsIconic(found) || IsZoomed(found)) ShowWindow(found, SW_RESTORE);
                    SetWindowPos(found, IntPtr.Zero, 100, 100, 640, 360, SWP_NOZORDER | SWP_NOACTIVATE);
                    embedTries = 0;
                    SetTimer(hwnd, (IntPtr)TIMER_EMBED, 400, IntPtr.Zero);
                }
                else if (findTries > 240)
                {
                    KillTimer(hwnd, (IntPtr)TIMER_FIND);
                    ShowBalloon(AppName, "Jendela aplikasi tidak ditemukan dalam 60 detik.");
                }
                break;

            case TIMER_EMBED:
                KillTimer(hwnd, (IntPtr)TIMER_EMBED);
                if (wallHwnd == IntPtr.Zero || !IsWindow(wallHwnd)) break;
                {
                    // Pastikan jendela benar-benar sudah kecil (browser kadang membesarkan dirinya lagi).
                    RECT cur;
                    GetWindowRect(wallHwnd, out cur);
                    if (GetParent(wallHwnd) == IntPtr.Zero && (cur.Right - cur.Left > 700 || cur.Bottom - cur.Top > 420) && ++embedTries < 20)
                    {
                        Trace("belum kecil (" + (cur.Right - cur.Left) + "x" + (cur.Bottom - cur.Top) + "), ulangi");
                        if (IsIconic(wallHwnd) || IsZoomed(wallHwnd)) ShowWindow(wallHwnd, SW_RESTORE);
                        SetWindowPos(wallHwnd, IntPtr.Zero, 100, 100, 640, 360, SWP_NOZORDER | SWP_NOACTIVATE);
                        SetTimer(hwnd, (IntPtr)TIMER_EMBED, 400, IntPtr.Zero);
                        break;
                    }
                }
                if (!Embed()) ShowBalloon(AppName, "Gagal menempelkan ke desktop. Coba \"Muat ulang\".");
                UpdateHooks();
                graceUntil = Environment.TickCount + 4000; // beri waktu menggambar sebelum boleh dijeda
                // Beberapa aplikasi (dan halaman web) mengubah ukuran sendiri setelah tampil -> rapikan lagi.
                reposLeft = 3;
                SetTimer(hwnd, (IntPtr)TIMER_REPOS, 1500, IntPtr.Zero);
                UpdateTip();
                TrimMemory();
                break;

            case TIMER_RESTART:
                KillTimer(hwnd, (IntPtr)TIMER_RESTART);
                StartWallpaper();
                break;

            case TIMER_REPOS:
                KillTimer(hwnd, (IntPtr)TIMER_REPOS);
                if (wallHwnd != IntPtr.Zero && IsWindow(wallHwnd) && !paused) Embed();
                if (--reposLeft > 0) SetTimer(hwnd, (IntPtr)TIMER_REPOS, 2500, IntPtr.Zero);
                break;
        }
    }

    // =====================================================================
    //  Menjalankan / menghentikan aplikasi wallpaper
    // =====================================================================
    static void StartWallpaper()
    {
        if (proc != null) StopWallpaper(false);
        if (appPath.Length == 0) return;
        ProcessStartInfo psi;
        if (IsUrl(appPath))
        {
            string browser = FindBrowser();
            if (browser == null)
            {
                ShowBalloon("Browser tidak ditemukan", "Microsoft Edge tidak ditemukan. Isi browser= di file konfigurasi.");
                UpdateTip();
                return;
            }
            KillStaleBrowser();
            CdpReset();
            psi = new ProcessStartInfo(browser, BrowserArgs(appPath));
            psi.WorkingDirectory = Path.GetDirectoryName(browser);
        }
        else
        {
            if (!File.Exists(appPath))
            {
                ShowBalloon("Aplikasi tidak ditemukan", appPath);
                UpdateTip();
                return;
            }
            psi = new ProcessStartInfo(appPath, appArgs);
            psi.WorkingDirectory = Path.GetDirectoryName(appPath);
        }
        try
        {
            psi.UseShellExecute = false;
            proc = Process.Start(psi);
            AddToJob(proc.Id);
        }
        catch (Exception ex)
        {
            proc = null;
            ShowBalloon("Gagal menjalankan aplikasi", ex.Message);
            UpdateTip();
            return;
        }
        // Prioritas rendah supaya aplikasi yang sedang Anda pakai tetap diutamakan.
        // (Browser mengatur prioritas prosesnya sendiri; menurunkannya membuat start jauh lebih lambat.)
        if (!IsUrl(appPath)) { try { proc.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { } }
        paused = false;
        manualPause = false;
        wallHwnd = IntPtr.Zero;
        findTries = 0;
        SetTimer(hwnd, (IntPtr)TIMER_FIND, 250, IntPtr.Zero);
        UpdateTip();
    }

    static void StopWallpaper(bool refresh)
    {
        RemoveHooks();
        KillTimer(hwnd, (IntPtr)TIMER_FIND);
        KillTimer(hwnd, (IntPtr)TIMER_EMBED);
        KillTimer(hwnd, (IntPtr)TIMER_REPOS);
        if (proc != null)
        {
            ResumeAll();
            List<int> tree = new List<int>();
            try
            {
                if (!proc.HasExited)
                {
                    tree = ProcessTree(proc.Id);
                    if (wallHwnd != IntPtr.Zero) PostMessageW(wallHwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    if (!proc.WaitForExit(1500)) proc.Kill();
                }
            }
            catch { }
            // Tutup juga proses anak yang tersisa (mis. proses renderer browser).
            foreach (int pid in tree)
            {
                try { using (Process p = Process.GetProcessById(pid)) if (!p.HasExited) p.Kill(); } catch { }
            }
        }
        CleanupProcess();
        if (refresh) RefreshDesktop();
        UpdateTip();
    }

    static void CleanupProcess()
    {
        RemoveHooks();
        ResumeAll();
        if (proc != null) { try { proc.Dispose(); } catch { } }
        proc = null;
        wallHwnd = IntPtr.Zero;
        paused = false;
    }

    // ---------------- URL / browser ----------------
    static bool IsUrl(string s)
    {
        return s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("file:", StringComparison.OrdinalIgnoreCase);
    }

    static string FindBrowser()
    {
        if (browserPath.Length > 0) return File.Exists(browserPath) ? browserPath : null;
        try
        {
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe"))
            {
                string p = k == null ? null : k.GetValue(null) as string;
                if (p != null && File.Exists(p)) return p;
            }
        }
        catch { }
        string[] guesses = {
            Path.Combine(Environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? "", @"Microsoft\Edge\Application\msedge.exe"),
            Path.Combine(Environment.GetEnvironmentVariable("ProgramFiles") ?? "", @"Microsoft\Edge\Application\msedge.exe") };
        foreach (string g in guesses) if (File.Exists(g)) return g;
        return null;
    }

    static string BrowserProfile()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"LiteWall\web");
    }

    // PID browser yang sedang memakai profil LiteWall (0 = tidak ada). Chromium membuat jendela pesan
    // "Chrome_MessageWindow" berjudul folder profilnya; dari situ kita tahu prosesnya tanpa WMI.
    static int BrowserProfileOwner()
    {
        IntPtr mw = FindWindowExW(new IntPtr(-3), IntPtr.Zero, "Chrome_MessageWindow", BrowserProfile());
        if (mw == IntPtr.Zero) return 0;
        uint pid;
        GetWindowThreadProcessId(mw, out pid);
        return (int)pid;
    }

    // Browser LiteWall yang tertinggal (mis. LiteWall sebelumnya ditutup paksa) akan "mengambil alih"
    // peluncuran baru: proses baru langsung keluar dan jendelanya tidak pernah ketemu. Tutup dulu.
    static void KillStaleBrowser()
    {
        for (int round = 0; round < 3; round++)
        {
            int owner = BrowserProfileOwner();
            if (owner == 0) return;
            Trace("tutup browser lama pid=" + owner);
            foreach (int pid in ProcessTree(owner))
            {
                try { using (Process p = Process.GetProcessById(pid)) if (!p.HasExited) p.Kill(); } catch { }
            }
            for (int i = 0; i < 20 && BrowserProfileOwner() == owner; i++) Thread.Sleep(100);
        }
    }

    // Semua proses wallpaper dimasukkan ke Job Object "kill on close": kalau LiteWall berhenti dengan
    // cara apa pun (termasuk ditutup paksa / crash), Windows ikut menutup aplikasi & browser-nya.
    static IntPtr job;
    static void AddToJob(int pid)
    {
        if (job == IntPtr.Zero)
        {
            job = CreateJobObjectW(IntPtr.Zero, null);
            if (job == IntPtr.Zero) return;
            JOBOBJECT_EXTENDED_LIMIT_INFORMATION info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            info.LimitFlags = 0x2000 | 0x800; // KILL_ON_JOB_CLOSE | BREAKAWAY_OK
            SetInformationJobObject(job, 9, ref info, Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION)));
        }
        IntPtr h = OpenProcess(PROCESS_SET_QUOTA | PROCESS_TERMINATE, false, pid);
        if (h == IntPtr.Zero) return;
        AssignProcessToJobObject(job, h); // gagal jika sudah masuk job ini -> abaikan
        CloseHandle(h);
    }
    static void AddTreeToJob(int root)
    {
        foreach (int pid in ProcessTree(root)) AddToJob(pid);
    }

    // Browser dijalankan dengan profil terpisah + fitur-fitur yang tidak perlu dimatikan agar hemat RAM.
    static string BrowserArgs(string url)
    {
        string profile = BrowserProfile();
        return "--user-data-dir=\"" + profile + "\"" +
               " --no-first-run --no-default-browser-check --disable-extensions --disable-sync" +
               " --remote-debugging-port=0" + // hanya 127.0.0.1; dipakai untuk roda mouse (Cdp.cs)
               " --disable-component-update --disable-default-apps --hide-crash-restore-bubble" +
               " --disable-backgrounding-occluded-windows --autoplay-policy=no-user-gesture-required" +
               " --disable-features=Translate,MediaRouter,OptimizationHints,CalculateNativeWinOcclusion,msEdgeSidebarV2" +
               (appArgs.Length > 0 ? " " + appArgs : "") +
               " --app=\"" + url + "\"";
    }

    static string DisplayName(string s)
    {
        if (IsUrl(s))
        {
            try
            {
                Uri u = new Uri(s);
                return u.IsFile ? Path.GetFileName(u.LocalPath) : u.Host + (u.AbsolutePath.Length > 1 ? u.AbsolutePath : "");
            }
            catch { return s; }
        }
        try { return Path.GetFileNameWithoutExtension(s); } catch { return s; }
    }

    // ---------------- Pohon proses (untuk jeda & tutup) ----------------
    static List<int> ProcessTree(int root)
    {
        List<int> result = new List<int>();
        Dictionary<int, List<int>> kids = new Dictionary<int, List<int>>();
        IntPtr snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snap == (IntPtr)(-1)) { result.Add(root); return result; }
        try
        {
            PROCESSENTRY32 pe = new PROCESSENTRY32();
            pe.dwSize = Marshal.SizeOf(typeof(PROCESSENTRY32));
            if (Process32FirstW(snap, ref pe))
            {
                do
                {
                    int parent = (int)pe.th32ParentProcessID, id = (int)pe.th32ProcessID;
                    List<int> l;
                    if (!kids.TryGetValue(parent, out l)) { l = new List<int>(); kids[parent] = l; }
                    l.Add(id);
                } while (Process32NextW(snap, ref pe));
            }
        }
        finally { CloseHandle(snap); }
        Queue<int> q = new Queue<int>();
        q.Enqueue(root);
        while (q.Count > 0)
        {
            int id = q.Dequeue();
            if (result.Contains(id)) continue;
            result.Add(id);
            List<int> l;
            if (kids.TryGetValue(id, out l)) foreach (int k in l) q.Enqueue(k);
        }
        return result;
    }

    static void SuspendAll()
    {
        foreach (int pid in ProcessTree(proc.Id))
        {
            IntPtr h = OpenProcess(PROCESS_SUSPEND_RESUME, false, pid);
            if (h == IntPtr.Zero) continue;
            if (NtSuspendProcess(h) == 0) suspendedPids.Add(pid);
            CloseHandle(h);
        }
    }

    static void ResumeAll()
    {
        foreach (int pid in suspendedPids)
        {
            IntPtr h = OpenProcess(PROCESS_SUSPEND_RESUME, false, pid);
            if (h == IntPtr.Zero) continue;
            NtResumeProcess(h);
            CloseHandle(h);
        }
        suspendedPids.Clear();
    }

    static void RefreshDesktop()
    {
        IntPtr progman = FindWindowW("Progman", null);
        if (progman != IntPtr.Zero) RedrawWindow(progman, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW);
        IntPtr w = IntPtr.Zero;
        while ((w = FindWindowExW(IntPtr.Zero, w, "WorkerW", null)) != IntPtr.Zero)
            RedrawWindow(w, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW);
    }

    // Cari jendela utama (terbesar & terlihat) milik proses aplikasi atau proses turunannya
    // (launcher / browser yang meluncurkan ulang dirinya).
    static List<int> findPids = new List<int>();
    static IntPtr findBest;
    static long findArea;
    static IntPtr FindMainWindow(int pid)
    {
        findPids = ProcessTree(pid);
        findBest = IntPtr.Zero; findArea = 0;
        EnumWindows(FindWindowCb, IntPtr.Zero);
        return findBest;
    }
    static bool FindWindowCb(IntPtr h, IntPtr l)
    {
        uint pid;
        GetWindowThreadProcessId(h, out pid);
        if (!IsWindowVisible(h) || GetWindow(h, GW_OWNER) != IntPtr.Zero || !findPids.Contains((int)pid)) return true;
        RECT r;
        GetWindowRect(h, out r);
        long area = (long)(r.Right - r.Left) * (r.Bottom - r.Top);
        if (area > findArea && (r.Right - r.Left) >= 50 && (r.Bottom - r.Top) >= 50) { findArea = area; findBest = h; }
        return true;
    }

    // =====================================================================
    //  Menempelkan jendela di belakang ikon desktop
    // =====================================================================
    static bool Embed()
    {
        IntPtr w = wallHwnd;
        if (w == IntPtr.Zero) return false;
        IntPtr progman = FindWindowW("Progman", null);
        if (progman == IntPtr.Zero) return false;

        // Minta Explorer membuat lapisan WorkerW di belakang ikon.
        IntPtr res;
        SendMessageTimeoutW(progman, 0x052C, (IntPtr)0xD, (IntPtr)1, SMTO_NORMAL, 1000, out res);

        // Rapikan jendela: tanpa bingkai, jadi child window.
        if (IsIconic(w) || IsZoomed(w)) ShowWindow(w, SW_RESTORE);
        long st = GetWL(w, GWL_STYLE);
        st &= ~(WS_POPUP | WS_CAPTION | WS_THICKFRAME | WS_SYSMENU | WS_MAXIMIZEBOX | WS_MINIMIZEBOX | WS_MAXIMIZE | WS_MINIMIZE);
        st |= WS_CHILD | WS_VISIBLE;
        SetWL(w, GWL_STYLE, st);
        long ex = GetWL(w, GWL_EXSTYLE);
        ex &= ~(WS_EX_DLGMODALFRAME | WS_EX_WINDOWEDGE | WS_EX_CLIENTEDGE | WS_EX_STATICEDGE | WS_EX_APPWINDOW | WS_EX_TOOLWINDOW);

        RECT r = TargetRect();
        CropChromiumFrame(w, ref r);
        IntPtr defView = FindWindowExW(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        IntPtr innerWorker = FindWindowExW(progman, IntPtr.Zero, "WorkerW", null);

        Trace("embed w=" + w + " defView=" + defView + " innerWorker=" + innerWorker + " rect=" + r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom);
        if (defView != IntPtr.Zero && innerWorker != IntPtr.Zero)
        {
            // Windows 11 24H2 ke atas: Progman -> [SHELLDLL_DefView (ikon), wallpaper kita, WorkerW]
            ex |= WS_EX_LAYERED;
            SetWL(w, GWL_EXSTYLE, ex);
            SetLayeredWindowAttributes(w, 0, 255, LWA_ALPHA);
            if (GetParent(w) != progman) SetParent(w, progman);
            MapWindowPoints(IntPtr.Zero, progman, ref r, 2);
            SetWindowPos(w, defView, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_FRAMECHANGED);
            SetWindowPos(innerWorker, w, 0, 0, 0, 0, SWP_NOACTIVATE | SWP_NOMOVE | SWP_NOSIZE);
        }
        else
        {
            // Windows 10 / 11 lama: WorkerW top-level di belakang jendela yang berisi ikon.
            SetWL(w, GWL_EXSTYLE, ex);
            IntPtr worker = FindLegacyWorkerW();
            if (worker == IntPtr.Zero) worker = progman;
            if (GetParent(w) != worker) SetParent(w, worker);
            MapWindowPoints(IntPtr.Zero, worker, ref r, 2);
            SetWindowPos(w, IntPtr.Zero, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_FRAMECHANGED);
        }
        return GetParent(w) != IntPtr.Zero;
    }

    // Browser (Edge/Chrome/Electron) menggambar bingkai judulnya sendiri di dalam jendela.
    // Ukur jarak area konten web ke tepi jendela, lalu perbesar jendela supaya bingkai itu terpotong di luar layar.
    static void CropChromiumFrame(IntPtr w, ref RECT target)
    {
        IntPtr content = FindWindowExW(w, IntPtr.Zero, "Chrome_RenderWidgetHostHWND", null);
        if (content == IntPtr.Zero) return;
        RECT wr, cr;
        if (!GetWindowRect(w, out wr) || !GetWindowRect(content, out cr)) return;
        int left = cr.Left - wr.Left, top = cr.Top - wr.Top, right = wr.Right - cr.Right, bottom = wr.Bottom - cr.Bottom;
        if (left < 0 || top < 0 || right < 0 || bottom < 0 || top > 200 || left > 100) return;
        target.Left -= left; target.Top -= top; target.Right += right; target.Bottom += bottom;
    }

    static IntPtr legacyWorker;
    static IntPtr FindLegacyWorkerW()
    {
        legacyWorker = IntPtr.Zero;
        EnumWindows(LegacyWorkerCb, IntPtr.Zero);
        return legacyWorker;
    }
    static bool LegacyWorkerCb(IntPtr h, IntPtr l)
    {
        if (FindWindowExW(h, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
        {
            legacyWorker = FindWindowExW(IntPtr.Zero, h, "WorkerW", null);
            return false;
        }
        return true;
    }

    static RECT TargetRect()
    {
        RECT r;
        if (span)
        {
            r.Left = GetSystemMetrics(SM_XVIRTUALSCREEN);
            r.Top = GetSystemMetrics(SM_YVIRTUALSCREEN);
            r.Right = r.Left + GetSystemMetrics(SM_CXVIRTUALSCREEN);
            r.Bottom = r.Top + GetSystemMetrics(SM_CYVIRTUALSCREEN);
        }
        else
        {
            r.Left = 0; r.Top = 0;
            r.Right = GetSystemMetrics(SM_CXSCREEN);
            r.Bottom = GetSystemMetrics(SM_CYSCREEN);
        }
        return r;
    }

    // =====================================================================
    //  Jeda otomatis (proses dibekukan -> 0% CPU/GPU)
    // =====================================================================
    static void UpdatePause()
    {
        bool should = false;
        // Hanya setelah jendela sudah ditempel; tunggu masa tenggang agar sempat menggambar dulu.
        if (proc != null && wallHwnd != IntPtr.Zero && GetParent(wallHwnd) != IntPtr.Zero)
        {
            bool inGrace = unchecked(graceUntil - Environment.TickCount) > 0;
            if (!inGrace && autoPause != 0) { try { ownPids = ProcessTree(proc.Id); } catch { } }
            should = manualPause || (!inGrace &&
                (locked
                 || (pauseOnBattery && OnBattery())
                 || (autoPause == 1 && CoveredByFullscreen())
                 || (autoPause == 2 && OtherAppActive())));
        }
        if (proc != null && should != paused)
        {
            try
            {
                if (should) SuspendAll(); else ResumeAll();
                paused = should;
                UpdateHooks();
                UpdateTip();
            }
            catch { }
        }
    }

    static bool OnBattery()
    {
        SYSTEM_POWER_STATUS s;
        return GetSystemPowerStatus(out s) && s.ACLineStatus == 0;
    }

    static bool IsShellClass(IntPtr h)
    {
        StringBuilder sb = new StringBuilder(64);
        GetClassNameW(h, sb, sb.Capacity);
        string c = sb.ToString();
        return c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd";
    }

    static bool IsCloaked(IntPtr h)
    {
        int cloaked = 0;
        try { DwmGetWindowAttribute(h, DWMWA_CLOAKED, out cloaked, 4); } catch { }
        return cloaked != 0;
    }

    static bool IsOwnWindow(IntPtr h)
    {
        if (h == hwnd) return true;
        if (proc == null) return false;
        uint pid;
        GetWindowThreadProcessId(h, out pid);
        return ownPids.Contains((int)pid);
    }

    static bool OtherAppActive()
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || IsShellClass(fg) || IsOwnWindow(fg) || IsCloaked(fg)) return false;
        return true;
    }

    // Monitor yang menampilkan wallpaper, dan apakah sudah tertutup penuh oleh jendela lain.
    static List<IntPtr> monHandles = new List<IntPtr>();
    static List<RECT> monRects = new List<RECT>();
    static bool[] monCovered;

    static bool CoveredByFullscreen()
    {
        monHandles.Clear(); monRects.Clear();
        if (span) EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, MonitorCb, IntPtr.Zero);
        else
        {
            POINT pt; pt.X = 0; pt.Y = 0;
            IntPtr hm = MonitorFromPoint(pt, MONITOR_DEFAULTTOPRIMARY);
            MONITORINFO mi = new MONITORINFO(); mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            if (GetMonitorInfoW(hm, ref mi)) { monHandles.Add(hm); monRects.Add(mi.rcMonitor); }
        }
        if (monHandles.Count == 0) return false;
        monCovered = new bool[monHandles.Count];
        EnumWindows(CoverCb, IntPtr.Zero);
        foreach (bool c in monCovered) if (!c) return false;
        return true;
    }

    static bool MonitorCb(IntPtr hm, IntPtr hdc, ref RECT rc, IntPtr data)
    {
        monHandles.Add(hm); monRects.Add(rc);
        return true;
    }

    static bool CoverCb(IntPtr h, IntPtr l)
    {
        if (!CoversMonitor(h)) return true;
        IntPtr hm = MonitorFromWindow(h, MONITOR_DEFAULTTONULL);
        RECT r = FrameRect(h);
        bool zoomed = IsZoomed(h);
        for (int i = 0; i < monHandles.Count; i++)
        {
            RECT m = monRects[i];
            if ((zoomed && hm == monHandles[i]) ||
                (r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom))
                monCovered[i] = true;
        }
        return true;
    }

    // Filter: jendela normal yang terlihat (bukan desktop, taskbar, overlay transparan, dsb).
    static bool CoversMonitor(IntPtr h)
    {
        if (!IsWindowVisible(h) || IsIconic(h)) return false;
        long ex = GetWL(h, GWL_EXSTYLE);
        if ((ex & (WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE)) != 0) return false;
        if (IsShellClass(h) || IsOwnWindow(h) || IsCloaked(h)) return false;
        return true;
    }

    static RECT FrameRect(IntPtr h)
    {
        RECT r;
        if (DwmGetWindowAttributeRect(h, DWMWA_EXTENDED_FRAME_BOUNDS, out r, Marshal.SizeOf(typeof(RECT))) != 0)
            GetWindowRect(h, out r);
        return r;
    }

    // =====================================================================
    //  Tray icon & menu
    // =====================================================================
    static NOTIFYICONDATA NewNid()
    {
        NOTIFYICONDATA n = new NOTIFYICONDATA();
        n.cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATA));
        n.hWnd = hwnd;
        n.uID = 1;
        n.szTip = ""; n.szInfo = ""; n.szInfoTitle = "";
        return n;
    }

    static void AddTrayIcon()
    {
        if (trayIcon == IntPtr.Zero)
        {
            IntPtr[] small = new IntPtr[1];
            if (ExtractIconExW(exePath, 0, null, small, 1) > 0 && small[0] != IntPtr.Zero) trayIcon = small[0];
            else if (ExtractIconExW(Path.Combine(Environment.SystemDirectory, "shell32.dll"), 34, null, small, 1) > 0) trayIcon = small[0];
            if (trayIcon == IntPtr.Zero) trayIcon = LoadIconW(IntPtr.Zero, (IntPtr)32512);
        }
        NOTIFYICONDATA n = NewNid();
        n.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        n.uCallbackMessage = (int)WM_TRAY;
        n.hIcon = trayIcon;
        n.szTip = TipText();
        Shell_NotifyIconW(NIM_DELETE, ref n);
        Shell_NotifyIconW(NIM_ADD, ref n);
    }

    static void RemoveTrayIcon()
    {
        NOTIFYICONDATA n = NewNid();
        Shell_NotifyIconW(NIM_DELETE, ref n);
    }

    static string TipText()
    {
        string s;
        if (appPath.Length == 0) s = "LiteWall - belum ada wallpaper";
        else
        {
            s = "LiteWall - " + DisplayName(appPath);
            if (proc == null) s += " (berhenti)";
            else if (wallHwnd == IntPtr.Zero) s += " (memuat...)";
            else if (paused) s += " (dijeda)";
        }
        return s.Length > 127 ? s.Substring(0, 127) : s;
    }

    static void UpdateTip()
    {
        NOTIFYICONDATA n = NewNid();
        n.uFlags = NIF_TIP;
        n.szTip = TipText();
        Shell_NotifyIconW(NIM_MODIFY, ref n);
    }

    static void ShowBalloon(string title, string text)
    {
        NOTIFYICONDATA n = NewNid();
        n.uFlags = NIF_INFO;
        n.szInfoTitle = title.Length > 63 ? title.Substring(0, 63) : title;
        n.szInfo = text.Length > 255 ? text.Substring(0, 255) : text;
        n.dwInfoFlags = 1; // NIIF_INFO
        Shell_NotifyIconW(NIM_MODIFY, ref n);
    }

    static string MenuText(string s) { return s.Replace("&", "&&"); }

    static void ShowMenu()
    {
        IntPtr menu = CreatePopupMenu();
        string status = TipText().Replace("LiteWall - ", "");
        AppendMenuW(menu, MF_STRING | MF_GRAYED, IntPtr.Zero, MenuText("LiteWall: " + status));
        AppendMenuW(menu, MF_SEPARATOR, IntPtr.Zero, null);
        AppendMenuW(menu, MF_STRING, (IntPtr)CMD_CHOOSE, "Pilih aplikasi / file HTML...");
        AppendMenuW(menu, MF_STRING, (IntPtr)CMD_URL, "Buka URL...");

        if (recent.Count > 0)
        {
            IntPtr sub = CreatePopupMenu();
            for (int i = 0; i < recent.Count; i++)
            {
                string label;
                if (IsUrl(recent[i][0])) label = recent[i][0];
                else
                {
                    label = Path.GetFileName(recent[i][0]);
                    if (recent[i][1].Length > 0) label += " " + recent[i][1];
                    label += "   (" + Path.GetDirectoryName(recent[i][0]) + ")";
                }
                if (label.Length > 90) label = label.Substring(0, 87) + "...";
                bool cur = string.Equals(recent[i][0], appPath, StringComparison.OrdinalIgnoreCase);
                AppendMenuW(sub, MF_STRING | (cur ? MF_CHECKED : 0), (IntPtr)(CMD_RECENT + i), MenuText(label));
            }
            AppendMenuW(sub, MF_SEPARATOR, IntPtr.Zero, null);
            AppendMenuW(sub, MF_STRING, (IntPtr)CMD_CLEARRECENT, "Bersihkan daftar");
            AppendMenuW(menu, MF_POPUP, sub, "Terakhir dipakai");
        }

        AppendMenuW(menu, MF_SEPARATOR, IntPtr.Zero, null);
        AppendMenuW(menu, MF_STRING | (manualPause ? MF_CHECKED : 0) | (proc == null ? MF_GRAYED : 0), (IntPtr)CMD_PAUSE, "Jeda");
        AppendMenuW(menu, MF_STRING | (appPath.Length == 0 ? MF_GRAYED : 0), (IntPtr)CMD_RELOAD, "Muat ulang");
        AppendMenuW(menu, MF_STRING | (proc == null ? MF_GRAYED : 0), (IntPtr)CMD_STOP, "Hentikan wallpaper");
        AppendMenuW(menu, MF_STRING | (interactive ? MF_CHECKED : 0), (IntPtr)CMD_INTERACTIVE, "Interaktif (bisa diklik && diketik)");
        AppendMenuW(menu, MF_SEPARATOR, IntPtr.Zero, null);

        IntPtr disp = CreatePopupMenu();
        AppendMenuW(disp, MF_STRING | (!span ? MF_CHECKED : 0), (IntPtr)CMD_PRIMARY, "Monitor utama saja");
        AppendMenuW(disp, MF_STRING | (span ? MF_CHECKED : 0), (IntPtr)CMD_SPAN, "Bentangkan ke semua monitor");
        AppendMenuW(menu, MF_POPUP, disp, "Tampilan");

        IntPtr ap = CreatePopupMenu();
        AppendMenuW(ap, MF_STRING | (autoPause == 0 ? MF_CHECKED : 0), (IntPtr)CMD_AP_OFF, "Tidak pernah");
        AppendMenuW(ap, MF_STRING | (autoPause == 1 ? MF_CHECKED : 0), (IntPtr)CMD_AP_FULL, "Saat ada aplikasi fullscreen / maximized");
        AppendMenuW(ap, MF_STRING | (autoPause == 2 ? MF_CHECKED : 0), (IntPtr)CMD_AP_FOCUS, "Saat aplikasi lain sedang aktif (paling hemat)");
        AppendMenuW(ap, MF_SEPARATOR, IntPtr.Zero, null);
        AppendMenuW(ap, MF_STRING | (pauseOnBattery ? MF_CHECKED : 0), (IntPtr)CMD_BATTERY, "Saat memakai baterai");
        AppendMenuW(menu, MF_POPUP, ap, "Jeda otomatis");

        AppendMenuW(menu, MF_STRING | (StartupEnabled() ? MF_CHECKED : 0), (IntPtr)CMD_STARTUP, "Jalankan saat Windows mulai");
        AppendMenuW(menu, MF_STRING, (IntPtr)CMD_EDITINI, "Buka file konfigurasi");
        AppendMenuW(menu, MF_SEPARATOR, IntPtr.Zero, null);
        AppendMenuW(menu, MF_STRING, (IntPtr)CMD_EXIT, "Keluar");

        POINT pt;
        GetCursorPos(out pt);
        SetForegroundWindow(hwnd);
        int cmd = TrackPopupMenu(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_BOTTOMALIGN, pt.X, pt.Y, 0, hwnd, IntPtr.Zero);
        PostMessageW(hwnd, 0, IntPtr.Zero, IntPtr.Zero);
        DestroyMenu(menu);
        if (cmd != 0) OnCommand(cmd);
        TrimMemory();
    }

    static void OnCommand(int cmd)
    {
        if (cmd >= CMD_RECENT && cmd < CMD_RECENT + recent.Count)
        {
            string[] r = recent[cmd - CMD_RECENT];
            SelectApp(r[0], r[1]);
            return;
        }
        switch (cmd)
        {
            case CMD_CHOOSE:
                {
                    string p = BrowseExe();
                    if (p != null)
                    {
                        string a = "";
                        foreach (string[] r in recent)
                            if (string.Equals(r[0], p, StringComparison.OrdinalIgnoreCase)) { a = r[1]; break; }
                        SelectApp(p, a);
                    }
                    break;
                }
            case CMD_URL:
                {
                    string init = IsUrl(appPath) ? appPath : "";
                    string clip = ClipboardText();
                    if (init.Length == 0 && clip != null && IsUrl(clip.Trim())) init = clip.Trim();
                    if (init.Length == 0) init = "https://";
                    string url = InputBox("LiteWall - Buka URL", "Masukkan alamat halaman web yang ingin dijadikan wallpaper:", init);
                    if (url == null) break;
                    url = url.Trim();
                    if (url.Length == 0 || url == "https://") break;
                    if (!IsUrl(url)) url = "https://" + url;
                    string a = "";
                    foreach (string[] r in recent)
                        if (string.Equals(r[0], url, StringComparison.OrdinalIgnoreCase)) { a = r[1]; break; }
                    SelectApp(url, a);
                    break;
                }
            case CMD_CLEARRECENT:
                recent.Clear();
                if (appPath.Length > 0) AddRecent(appPath, appArgs);
                SaveConfig();
                break;
            case CMD_PAUSE:
                manualPause = !manualPause;
                UpdatePause();
                break;
            case CMD_RELOAD:
                LoadConfig();
                StopWallpaper(true);
                StartWallpaper();
                break;
            case CMD_STOP:
                StopWallpaper(true);
                appPath = ""; appArgs = "";
                SaveConfig();
                UpdateTip();
                break;
            case CMD_INTERACTIVE: interactive = !interactive; SaveConfig(); UpdateHooks(); break;
            case CMD_PRIMARY: span = false; SaveConfig(); if (wallHwnd != IntPtr.Zero) Embed(); break;
            case CMD_SPAN: span = true; SaveConfig(); if (wallHwnd != IntPtr.Zero) Embed(); break;
            case CMD_AP_OFF: autoPause = 0; SaveConfig(); UpdatePause(); break;
            case CMD_AP_FULL: autoPause = 1; SaveConfig(); UpdatePause(); break;
            case CMD_AP_FOCUS: autoPause = 2; SaveConfig(); UpdatePause(); break;
            case CMD_BATTERY: pauseOnBattery = !pauseOnBattery; SaveConfig(); UpdatePause(); break;
            case CMD_STARTUP: SetStartup(!StartupEnabled()); break;
            case CMD_EDITINI:
                SaveConfig();
                try { Process.Start("notepad.exe", "\"" + iniPath + "\""); } catch { }
                ShowBalloon(AppName, "Setelah menyimpan file konfigurasi, pilih \"Muat ulang\".");
                break;
            case CMD_EXIT:
                DestroyWindow(hwnd);
                break;
        }
    }

    static void SelectApp(string path, string a)
    {
        appPath = path;
        appArgs = a ?? "";
        AddRecent(appPath, appArgs);
        SaveConfig();
        StopWallpaper(false);
        StartWallpaper();
    }

    static string BrowseExe()
    {
        IntPtr buf = Marshal.AllocHGlobal(1040 * 2);
        try
        {
            for (int i = 0; i < 1040 * 2; i++) Marshal.WriteByte(buf, i, 0);
            OPENFILENAME ofn = new OPENFILENAME();
            ofn.lStructSize = Marshal.SizeOf(typeof(OPENFILENAME));
            ofn.hwndOwner = hwnd;
            ofn.lpstrFilter = "Aplikasi atau halaman web (*.exe;*.html;*.htm)\0*.exe;*.html;*.htm\0Semua file (*.*)\0*.*\0";
            ofn.nFilterIndex = 1;
            ofn.lpstrFile = buf;
            ofn.nMaxFile = 1040;
            ofn.lpstrTitle = "Pilih aplikasi atau file HTML untuk dijadikan wallpaper";
            if (appPath.Length > 0 && !IsUrl(appPath)) ofn.lpstrInitialDir = Path.GetDirectoryName(appPath);
            ofn.Flags = OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR | OFN_EXPLORER;
            SetForegroundWindow(hwnd);
            if (!GetOpenFileNameW(ref ofn)) return null;
            string s = Marshal.PtrToStringUni(buf);
            if (string.IsNullOrEmpty(s)) return null;
            string ext = Path.GetExtension(s).ToLowerInvariant();
            if (ext == ".html" || ext == ".htm") return new Uri(s).AbsoluteUri; // file:///... dibuka lewat browser
            return s;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    static bool StartupEnabled()
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && k.GetValue(AppName) != null;
        }
        catch { return false; }
    }

    static void SetStartup(bool on)
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue(AppName, "\"" + exePath + "\"");
                else k.DeleteValue(AppName, false);
            }
        }
        catch (Exception ex) { ShowBalloon(AppName, ex.Message); }
    }

    static void TrimMemory()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        SetProcessWorkingSetSize(GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1));
    }

    // =====================================================================
    //  Kotak input kecil (Win32 murni) untuk memasukkan URL
    // =====================================================================
    static IntPtr inputWnd, inputEdit;
    static string inputResult;
    static bool inputOpen;
    static WndProcDelegate inputProcRef;
    static int inputDpi = 96;
    static int S(int v) { return v * inputDpi / 96; }

    static string InputBox(string title, string prompt, string init)
    {
        if (inputOpen) return null;
        IntPtr inst = GetModuleHandleW(null);
        if (inputProcRef == null)
        {
            inputProcRef = InputProc;
            WNDCLASSEX wc = new WNDCLASSEX();
            wc.cbSize = Marshal.SizeOf(typeof(WNDCLASSEX));
            wc.lpfnWndProc = Marshal.GetFunctionPointerForDelegate(inputProcRef);
            wc.hInstance = inst;
            wc.lpszClassName = "LiteWallInput";
            wc.hbrBackground = (IntPtr)(COLOR_WINDOW + 1);
            wc.hCursor = LoadCursorW(IntPtr.Zero, (IntPtr)32512);
            wc.hIcon = trayIcon;
            RegisterClassExW(ref wc);
        }
        try { inputDpi = (int)GetDpiForSystem(); } catch { inputDpi = 96; }

        int w = S(560), h = S(175);
        int x = (GetSystemMetrics(SM_CXSCREEN) - w) / 2, y = (GetSystemMetrics(SM_CYSCREEN) - h) / 2;
        inputResult = null;
        inputOpen = true;
        inputWnd = CreateWindowExW((int)(WS_EX_TOPMOST | WS_EX_DLGMODALFRAME), "LiteWallInput", title,
            (int)(WS_CAPTION | WS_SYSMENU), x, y, w, h, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero);
        RECT cr;
        GetClientRect(inputWnd, out cr);
        int cw = cr.Right, ch = cr.Bottom;
        const int child = 0x50000000; // WS_CHILD | WS_VISIBLE
        IntPtr lbl = CreateWindowExW(0, "STATIC", prompt, child, S(14), S(12), cw - S(28), S(20), inputWnd, IntPtr.Zero, inst, IntPtr.Zero);
        inputEdit = CreateWindowExW((int)WS_EX_CLIENTEDGE, "EDIT", init, child | 0x10000 | 0x80, S(14), S(38), cw - S(28), S(26), inputWnd, (IntPtr)100, inst, IntPtr.Zero);
        IntPtr ok = CreateWindowExW(0, "BUTTON", "OK", child | 0x10000 | 1, cw - S(196), ch - S(44), S(88), S(30), inputWnd, (IntPtr)1, inst, IntPtr.Zero);
        IntPtr cancel = CreateWindowExW(0, "BUTTON", "Batal", child | 0x10000, cw - S(102), ch - S(44), S(88), S(30), inputWnd, (IntPtr)2, inst, IntPtr.Zero);
        IntPtr font = CreateFontW(-S(12), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        foreach (IntPtr c in new IntPtr[] { lbl, inputEdit, ok, cancel }) SendMessageW(c, WM_SETFONT, font, (IntPtr)1);

        ShowWindow(inputWnd, 5);
        SetForegroundWindow(inputWnd);
        SetFocus(inputEdit);
        SendMessageW(inputEdit, EM_SETSEL, IntPtr.Zero, (IntPtr)(-1));

        MSG msg;
        bool quit = false;
        while (inputOpen)
        {
            int r = GetMessageW(out msg, IntPtr.Zero, 0, 0);
            if (r <= 0) { quit = true; break; }
            if (!IsDialogMessageW(inputWnd, ref msg)) { TranslateMessage(ref msg); DispatchMessageW(ref msg); }
        }
        DeleteObject(font);
        if (quit) PostQuitMessage(0);
        return inputResult;
    }

    static IntPtr InputProc(IntPtr h, uint m, IntPtr w, IntPtr l)
    {
        try
        {
            switch (m)
            {
                case WM_COMMAND:
                    {
                        int id = (int)(w.ToInt64() & 0xFFFF);
                        if (id == 1)
                        {
                            int n = GetWindowTextLengthW(inputEdit);
                            StringBuilder sb = new StringBuilder(n + 1);
                            GetWindowTextW(inputEdit, sb, n + 1);
                            inputResult = sb.ToString();
                            DestroyWindow(h);
                            return IntPtr.Zero;
                        }
                        if (id == 2) { DestroyWindow(h); return IntPtr.Zero; }
                        break;
                    }
                case WM_CTLCOLORSTATIC:
                    SetBkColor(w, GetSysColor(COLOR_WINDOW));
                    return GetSysColorBrush(COLOR_WINDOW);
                case WM_CLOSE:
                    DestroyWindow(h);
                    return IntPtr.Zero;
                case WM_DESTROY:
                    inputOpen = false;
                    return IntPtr.Zero;
            }
        }
        catch { }
        return DefWindowProcW(h, m, w, l);
    }

    static string ClipboardText()
    {
        if (!OpenClipboard(hwnd)) return null;
        try
        {
            IntPtr data = GetClipboardData(13); // CF_UNICODETEXT
            if (data == IntPtr.Zero) return null;
            IntPtr p = GlobalLock(data);
            if (p == IntPtr.Zero) return null;
            try
            {
                string s = Marshal.PtrToStringUni(p);
                return s != null && s.Length < 2048 ? s : null;
            }
            finally { GlobalUnlock(data); }
        }
        catch { return null; }
        finally { CloseClipboard(); }
    }

    // =====================================================================
    //  Diagnostik: LiteWall.exe --diag  -> menulis LiteWall-diag.txt
    // =====================================================================
    static StringBuilder diag;
    static void WriteDiag()
    {
        diag = new StringBuilder();
        diag.AppendLine("LiteWall diag " + DateTime.Now);
        diag.AppendLine("OS: " + Environment.OSVersion + "  64bit proc: " + (IntPtr.Size == 8));
        IntPtr progman = FindWindowW("Progman", null);
        IntPtr res;
        SendMessageTimeoutW(progman, 0x052C, (IntPtr)0xD, (IntPtr)1, SMTO_NORMAL, 1000, out res);
        diag.AppendLine("Progman: " + progman);
        diag.AppendLine("  DefView di Progman: " + FindWindowExW(progman, IntPtr.Zero, "SHELLDLL_DefView", null));
        diag.AppendLine("  WorkerW di Progman: " + FindWindowExW(progman, IntPtr.Zero, "WorkerW", null));
        diag.AppendLine("  WorkerW legacy: " + FindLegacyWorkerW());
        RECT t = TargetRect();
        diag.AppendLine("Target rect: " + t.Left + "," + t.Top + " - " + t.Right + "," + t.Bottom);
        diag.AppendLine("Tertutup fullscreen: " + CoveredByFullscreen());
        diag.AppendLine("Jendela yang dihitung menutupi layar:");
        EnumWindows(DiagCb, IntPtr.Zero);
        diag.AppendLine("Baterai: " + OnBattery());
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(exePath), "LiteWall-diag.txt"), diag.ToString());
    }
    static bool DiagCb(IntPtr h, IntPtr l)
    {
        if (!CoversMonitor(h)) return true;
        RECT r = FrameRect(h);
        RECT m = monRects.Count > 0 ? monRects[0] : TargetRect();
        if (IsZoomed(h) || (r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom))
        {
            StringBuilder c = new StringBuilder(128), tt = new StringBuilder(128);
            GetClassNameW(h, c, 128); GetWindowTextW(h, tt, 128);
            diag.AppendLine("  " + h + " class=" + c + " title=\"" + tt + "\" zoomed=" + IsZoomed(h));
        }
        return true;
    }

    // =====================================================================
    //  Win32 interop
    // =====================================================================
    delegate IntPtr WndProcDelegate(IntPtr h, uint m, IntPtr w, IntPtr l);
    delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
    delegate bool MonitorEnumProc(IntPtr hm, IntPtr hdc, ref RECT rc, IntPtr data);

    const uint WM_DESTROY = 0x0002, WM_CLOSE = 0x0010, WM_QUERYENDSESSION = 0x0011, WM_ENDSESSION = 0x0016,
               WM_SETTINGCHANGE = 0x001A, WM_DISPLAYCHANGE = 0x007E, WM_TIMER = 0x0113, WM_WTSSESSION_CHANGE = 0x02B1;
    const int WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205;
    const long SPI_SETWORKAREA = 0x2F, WTS_SESSION_LOCK = 7, WTS_SESSION_UNLOCK = 8;

    const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    const long WS_POPUP = 0x80000000L, WS_CHILD = 0x40000000L, WS_MINIMIZE = 0x20000000L, WS_VISIBLE = 0x10000000L,
               WS_MAXIMIZE = 0x01000000L, WS_CAPTION = 0x00C00000L, WS_SYSMENU = 0x00080000L, WS_THICKFRAME = 0x00040000L,
               WS_MINIMIZEBOX = 0x00020000L, WS_MAXIMIZEBOX = 0x00010000L;
    const long WS_EX_DLGMODALFRAME = 0x1, WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_WINDOWEDGE = 0x100,
               WS_EX_CLIENTEDGE = 0x200, WS_EX_APPWINDOW = 0x40000, WS_EX_STATICEDGE = 0x20000, WS_EX_LAYERED = 0x80000,
               WS_EX_NOACTIVATE = 0x08000000;
    const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_FRAMECHANGED = 0x20, SWP_SHOWWINDOW = 0x40;
    const int SW_RESTORE = 9;
    const uint GW_OWNER = 4;
    const uint SMTO_NORMAL = 0;
    const uint LWA_ALPHA = 2;
    const uint RDW_INVALIDATE = 0x1, RDW_ERASE = 0x4, RDW_ALLCHILDREN = 0x80, RDW_UPDATENOW = 0x100;
    const int SM_CXSCREEN = 0, SM_CYSCREEN = 1, SM_XVIRTUALSCREEN = 76, SM_YVIRTUALSCREEN = 77, SM_CXVIRTUALSCREEN = 78, SM_CYVIRTUALSCREEN = 79;
    const uint MONITOR_DEFAULTTONULL = 0, MONITOR_DEFAULTTOPRIMARY = 1;
    const int DWMWA_EXTENDED_FRAME_BOUNDS = 9, DWMWA_CLOAKED = 14;
    const int NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2;
    const int NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 0x10;
    const uint MF_STRING = 0, MF_GRAYED = 1, MF_CHECKED = 8, MF_POPUP = 0x10, MF_SEPARATOR = 0x800;
    const uint TPM_RIGHTBUTTON = 0x2, TPM_BOTTOMALIGN = 0x20, TPM_RETURNCMD = 0x100;
    const int OFN_NOCHANGEDIR = 0x8, OFN_PATHMUSTEXIST = 0x800, OFN_FILEMUSTEXIST = 0x1000, OFN_EXPLORER = 0x80000;

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam; public IntPtr lParam; public uint time; public POINT pt; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASSEX
    {
        public int cbSize; public int style; public IntPtr lpfnWndProc; public int cbClsExtra; public int cbWndExtra;
        public IntPtr hInstance; public IntPtr hIcon; public IntPtr hCursor; public IntPtr hbrBackground;
        public string lpszMenuName; public string lpszClassName; public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NOTIFYICONDATA
    {
        public int cbSize; public IntPtr hWnd; public int uID; public int uFlags; public int uCallbackMessage; public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState; public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags; public Guid guidItem; public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct OPENFILENAME
    {
        public int lStructSize; public IntPtr hwndOwner; public IntPtr hInstance; public string lpstrFilter;
        public IntPtr lpstrCustomFilter; public int nMaxCustFilter; public int nFilterIndex; public IntPtr lpstrFile;
        public int nMaxFile; public IntPtr lpstrFileTitle; public int nMaxFileTitle; public string lpstrInitialDir;
        public string lpstrTitle; public int Flags; public short nFileOffset; public short nFileExtension;
        public string lpstrDefExt; public IntPtr lCustData; public IntPtr lpfnHook; public string lpTemplateName;
        public IntPtr pvReserved; public int dwReserved; public int FlagsEx;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

    [StructLayout(LayoutKind.Sequential)]
    struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClassExW(ref WNDCLASSEX wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowExW(int ex, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] static extern IntPtr DefWindowProcW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern int GetMessageW(out MSG msg, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessageW(ref MSG msg);
    [DllImport("user32.dll")] static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessageW(string s);
    [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SetTimer(IntPtr h, IntPtr id, uint ms, IntPtr fn);
    [DllImport("user32.dll")] static extern bool KillTimer(IntPtr h, IntPtr id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int MessageBoxW(IntPtr h, string text, string caption, uint type);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowW(string cls, string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeoutW(IntPtr h, uint m, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern int MapWindowPoints(IntPtr from, IntPtr to, ref RECT r, uint n);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr h, IntPtr rc, IntPtr rgn, uint flags);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfoW(IntPtr hm, ref MONITORINFO mi);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc cb, IntPtr data);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong32(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] static extern int SetWindowLong32(IntPtr h, int i, int v);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr64(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr64(IntPtr h, int i, IntPtr v);
    static long GetWL(IntPtr h, int i)
    {
        return IntPtr.Size == 8 ? GetWindowLongPtr64(h, i).ToInt64() : (long)(uint)GetWindowLong32(h, i);
    }
    static void SetWL(IntPtr h, int i, long v)
    {
        if (IntPtr.Size == 8) SetWindowLongPtr64(h, i, new IntPtr(v));
        else SetWindowLong32(h, i, unchecked((int)(uint)v));
    }

    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool AppendMenuW(IntPtr menu, uint flags, IntPtr id, string text);
    [DllImport("user32.dll")] static extern int TrackPopupMenu(IntPtr menu, uint flags, int x, int y, int reserved, IntPtr h, IntPtr rc);
    [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT pt);
    [DllImport("user32.dll")] static extern IntPtr LoadIconW(IntPtr inst, IntPtr name);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIconW(int msg, ref NOTIFYICONDATA data);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern uint ExtractIconExW(string file, int index, IntPtr[] large, IntPtr[] small, uint n);
    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode)] static extern bool GetOpenFileNameW(ref OPENFILENAME ofn);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] static extern int DwmGetWindowAttributeRect(IntPtr h, int attr, out RECT value, int size);
    [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(IntPtr h, int flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string name);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);
    [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);
    const uint WM_SETFONT = 0x0030, WM_COMMAND = 0x0111, WM_CTLCOLORSTATIC = 0x0138, EM_SETSEL = 0x00B1;
    const int COLOR_WINDOW = 5;
    const uint TH32CS_SNAPPROCESS = 0x2, PROCESS_SUSPEND_RESUME = 0x0800;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PROCESSENTRY32
    {
        public int dwSize; public uint cntUsage; public uint th32ProcessID; public IntPtr th32DefaultHeapID;
        public uint th32ModuleID; public uint cntThreads; public uint th32ParentProcessID; public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }

    [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr snap, ref PROCESSENTRY32 pe);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr snap, ref PROCESSENTRY32 pe);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr h);
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr h);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint fmt);
    [DllImport("user32.dll")] static extern bool IsDialogMessageW(IntPtr dlg, ref MSG msg);
    [DllImport("user32.dll")] static extern IntPtr SetFocus(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr SendMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern int GetWindowTextLengthW(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr LoadCursorW(IntPtr inst, IntPtr name);
    [DllImport("user32.dll")] static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] static extern uint GetSysColor(int i);
    [DllImport("user32.dll")] static extern IntPtr GetSysColorBrush(int i);
    [DllImport("gdi32.dll")] static extern uint SetBkColor(IntPtr hdc, uint color);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateFontW(int h, int w, int esc, int orient, int weight, uint italic, uint underline, uint strike, uint charset, uint outPrec, uint clipPrec, uint quality, uint pitch, string face);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObjectW(IntPtr attr, string name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int cls, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, int len);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr proc);
    const uint PROCESS_SET_QUOTA = 0x0100, PROCESS_TERMINATE = 0x0001;

    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
        public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("ntdll.dll")] static extern int NtSuspendProcess(IntPtr proc);
    [DllImport("ntdll.dll")] static extern int NtResumeProcess(IntPtr proc);
}

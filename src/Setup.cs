// LiteWall Setup - installer mandiri (satu exe) tanpa perlu hak admin.
//
//   LiteWall-Setup.exe              pasang / perbarui (dengan pertanyaan)
//   LiteWall-Setup.exe /S           pasang tanpa pertanyaan (tanpa autostart, tidak langsung dijalankan)
//   Uninstall.exe /uninstall [/S]   hapus (dipanggil dari "Aplikasi terinstal" Windows)
//
// File program disisipkan sebagai resource saat build (lihat build.ps1). Lokasi pemasangan:
// %LOCALAPPDATA%\Programs\LiteWall. Pengaturan (LiteWall.ini) dipertahankan saat memperbarui.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

[assembly: AssemblyTitle("LiteWall Setup")]
[assembly: AssemblyProduct("LiteWall")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

static class Setup
{
    const string AppName = "LiteWall";
    const string Version = "1.0.0";
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\LiteWall";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    // resource -> path relatif di folder pemasangan
    static readonly string[,] Payload = {
        { "LiteWall.exe", "LiteWall.exe" },
        { "LiteWall.exe.config", "LiteWall.exe.config" },
        { "DemoWallpaper.exe", @"demo\DemoWallpaper.exe" },
        { "README.md", "README.md" },
    };

    static bool silent;

    [STAThread]
    static int Main(string[] args)
    {
        bool uninstall = false;
        string cleanupDir = null;
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i].ToLowerInvariant();
            if (a == "/s" || a == "/silent") silent = true;
            else if (a == "/uninstall") uninstall = true;
            else if (a == "/cleanup" && i + 1 < args.Length) cleanupDir = args[++i];
        }
        try
        {
            if (cleanupDir != null) return Cleanup(cleanupDir);
            return uninstall ? Uninstall() : Install();
        }
        catch (Exception ex)
        {
            Msg("Terjadi kesalahan:\n\n" + ex.Message, 0x10);
            return 1;
        }
    }

    static string InstallDir()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\LiteWall");
    }

    static string ShortcutPath()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "LiteWall.lnk");
    }

    // =====================================================================
    //  Pasang
    // =====================================================================
    static int Install()
    {
        string dir = InstallDir();
        string exe = Path.Combine(dir, "LiteWall.exe");
        bool upgrade = File.Exists(exe);

        if (!silent)
        {
            string q = (upgrade ? "LiteWall sudah terpasang. Perbarui ke versi " + Version + "?\n\nPengaturan Anda tetap disimpan."
                                : "Pasang LiteWall " + Version + "?") +
                       "\n\nLokasi: " + dir +
                       "\n\nLiteWall adalah wallpaper hidup yang ringan: aplikasi .exe atau halaman web " +
                       "(misalnya dashboard pribadi) di belakang ikon desktop.";
            if (Msg(q, 0x24) != 6) return 2; // Yes/No, ikon tanya
        }

        bool wasRunning = CloseRunningLiteWall();

        Directory.CreateDirectory(Path.Combine(dir, "demo"));
        Assembly asm = Assembly.GetExecutingAssembly();
        for (int i = 0; i < Payload.GetLength(0); i++)
        {
            string target = Path.Combine(dir, Payload[i, 1]);
            using (Stream s = asm.GetManifestResourceStream(Payload[i, 0]))
            {
                if (s == null) throw new Exception("Isi installer rusak: " + Payload[i, 0] + " tidak ada.");
                WriteFileRetry(target, s);
            }
        }
        // Installer ini sendiri disalin menjadi uninstaller.
        File.Copy(Assembly.GetExecutingAssembly().Location, Path.Combine(dir, "Uninstall.exe"), true);

        CreateShortcut(ShortcutPath(), exe, dir, "Wallpaper hidup yang ringan");
        RegisterUninstall(dir, exe);

        bool startup;
        bool runNow;
        if (silent)
        {
            startup = StartupValue() != null; // jangan ubah pilihan lama
            runNow = wasRunning;
        }
        else
        {
            startup = Msg("Jalankan LiteWall otomatis setiap kali Windows mulai?", 0x24) == 6;
            runNow = true;
        }
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            if (startup) k.SetValue(AppName, "\"" + exe + "\"");
            else k.DeleteValue(AppName, false);
        }

        if (runNow) Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = dir, UseShellExecute = false });

        if (!silent)
            Msg("LiteWall berhasil " + (upgrade ? "diperbarui" : "dipasang") + ".\n\n" +
                "Ikonnya ada di system tray (pojok kanan bawah). Klik ikon itu lalu pilih \"Buka URL...\" " +
                "atau \"Pilih aplikasi / file HTML...\".\n\n" +
                "LiteWall juga ada di menu Start. Untuk menghapusnya: Settings > Apps > Installed apps > LiteWall.", 0x40);
        return 0;
    }

    static void WriteFileRetry(string target, Stream s)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using (FileStream f = new FileStream(target, FileMode.Create, FileAccess.Write))
                    s.CopyTo(f);
                return;
            }
            catch (IOException)
            {
                if (attempt >= 20) throw;
                Thread.Sleep(250); // exe lama mungkin baru saja ditutup
                s.Position = 0;
            }
        }
    }

    static void RegisterUninstall(string dir, string exe)
    {
        long size = 0;
        foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) size += new FileInfo(f).Length;
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(UninstallKey))
        {
            string un = Path.Combine(dir, "Uninstall.exe");
            k.SetValue("DisplayName", "LiteWall");
            k.SetValue("DisplayVersion", Version);
            k.SetValue("Publisher", "LiteWall");
            k.SetValue("InstallLocation", dir);
            k.SetValue("DisplayIcon", exe);
            k.SetValue("UninstallString", "\"" + un + "\" /uninstall");
            k.SetValue("QuietUninstallString", "\"" + un + "\" /uninstall /S");
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            k.SetValue("EstimatedSize", (int)(size / 1024), RegistryValueKind.DWord);
            k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
        }
    }

    static string StartupValue()
    {
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
            return k == null ? null : k.GetValue(AppName) as string;
    }

    // =====================================================================
    //  Hapus
    // =====================================================================
    static int Uninstall()
    {
        string dir = InstallDir();
        if (!silent && Msg("Hapus LiteWall dari komputer ini?", 0x24) != 6) return 2;

        bool removeData = false;
        string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LiteWall");
        if (!silent && Directory.Exists(data))
            removeData = Msg("Hapus juga data halaman web (profil browser LiteWall)?\n\n" +
                             "Isinya antara lain data yang disimpan halaman wallpaper Anda, misalnya daftar to-do " +
                             "jika halaman itu menyimpan datanya di browser.\n\nPilih \"No\" untuk menyimpannya.", 0x124) == 6;

        CloseRunningLiteWall();

        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
            if (k != null) k.DeleteValue(AppName, false);
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
        try { File.Delete(ShortcutPath()); } catch { }

        if (removeData) { try { Directory.Delete(data, true); } catch { } }

        // Uninstall.exe tidak bisa menghapus dirinya sendiri: salinan sementara yang menghapus folder program.
        string tmp = Path.Combine(Path.GetTempPath(), "LiteWall-uninstall-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".exe");
        File.Copy(Assembly.GetExecutingAssembly().Location, tmp, true);
        Process.Start(new ProcessStartInfo(tmp, "/cleanup \"" + dir + "\"" + (silent ? " /S" : "")) { UseShellExecute = false });
        return 0;
    }

    static int Cleanup(string dir)
    {
        // Pengaman: hanya folder pemasangan LiteWall yang boleh dihapus.
        string expected = Path.GetFullPath(InstallDir()).TrimEnd('\\');
        if (!string.Equals(Path.GetFullPath(dir).TrimEnd('\\'), expected, StringComparison.OrdinalIgnoreCase)) return 3;
        for (int attempt = 0; attempt < 40 && Directory.Exists(dir); attempt++)
        {
            try { Directory.Delete(dir, true); }
            catch { Thread.Sleep(250); }
        }
        if (!silent)
        {
            if (Directory.Exists(dir)) Msg("LiteWall sudah dihapus, tetapi sebagian file di\n" + dir + "\nmasih dipakai. Hapus folder itu secara manual.", 0x30);
            else Msg("LiteWall sudah dihapus.", 0x40);
        }
        // Salinan sementara ini dihapus oleh Windows saat restart berikutnya.
        MoveFileExW(Assembly.GetExecutingAssembly().Location, null, 4 /* MOVEFILE_DELAY_UNTIL_REBOOT */);
        return 0;
    }

    // =====================================================================
    //  Bantuan
    // =====================================================================
    // Tutup LiteWall yang sedang berjalan secara normal (perintah "Keluar"), supaya wallpaper dilepas dengan rapi.
    static bool CloseRunningLiteWall()
    {
        bool any = false;
        IntPtr h = FindWindowW("LiteWallHost", null);
        if (h != IntPtr.Zero) { any = true; PostMessageW(h, 0x0111 /* WM_COMMAND */, (IntPtr)99 /* Keluar */, IntPtr.Zero); }
        // LiteWall hanya boleh berjalan satu salinan, jadi tunggu semua salinan (di folder mana pun) tertutup.
        for (int i = 0; i < 40; i++)
        {
            Process[] list = Process.GetProcessesByName("LiteWall");
            bool alive = list.Length > 0;
            foreach (Process p in list)
            {
                any = true;
                try { if (i == 30) p.Kill(); } // tidak menanggapi -> paksa (Edge ikut tertutup lewat Job Object)
                catch { }
                finally { p.Dispose(); }
            }
            if (!alive) break;
            Thread.Sleep(150);
        }
        return any;
    }

    static void CreateShortcut(string lnk, string target, string workDir, string desc)
    {
        Type t = Type.GetTypeFromProgID("WScript.Shell");
        object shell = Activator.CreateInstance(t);
        try
        {
            object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
            Type st = sc.GetType();
            st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
            st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir });
            st.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { desc });
            st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { target + ",0" });
            st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
            Marshal.FinalReleaseComObject(sc);
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }

    static int Msg(string text, uint flags)
    {
        if (silent) return 6;
        return MessageBoxW(IntPtr.Zero, text, "LiteWall Setup", flags | 0x10000 /* MB_SETFOREGROUND */);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int MessageBoxW(IntPtr h, string text, string caption, uint type);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowW(string cls, string name);
    [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool MoveFileExW(string from, string to, int flags);
}

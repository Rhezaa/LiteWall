// LiteWall - mode interaktif: klik, seret, gulir dan ketik di desktop diteruskan ke wallpaper.
//
// Wallpaper berada DI BELAKANG lapisan ikon desktop (SHELLDLL_DefView), jadi Windows mengirim
// semua input ke desktop, bukan ke wallpaper. LiteWall memasang hook mouse & keyboard tingkat rendah
// (hanya selama wallpaper tampil dan tidak dijeda): bila kursor berada di atas desktop yang kosong,
// pesan mouse dikirim ulang ke jendela wallpaper; setelah Anda mengklik wallpaper, ketikan juga
// diteruskan sampai Anda mengklik/berpindah ke jendela lain.
using System;
using System.Runtime.InteropServices;

static partial class LiteWall
{
    static bool interactive = true;

    delegate IntPtr LowLevelProc(int code, IntPtr w, IntPtr l);
    static LowLevelProc mouseProcRef, keyProcRef;   // disimpan agar tidak dibuang GC
    static IntPtr mouseHook, keyHook;

    static IntPtr inputTarget;                     // jendela penerima input di dalam wallpaper
    static IntPtr deskProgman, deskView, deskList, deskWorker;
    static bool mouseInside;                       // kursor sedang di atas wallpaper
    static int heldButtons;                        // MK_LBUTTON / MK_MBUTTON yang ditekan di wallpaper
    static bool rightHeld;                         // klik kanan dimulai di atas desktop
    static bool keyActive;                         // ketikan sedang diarahkan ke wallpaper
    static IntPtr keyFg;                           // jendela foreground saat wallpaper diklik
    static readonly bool[] keyDown = new bool[256];

    // ---------------- Pasang / lepas hook ----------------
    static void UpdateHooks()
    {
        bool want = interactive && proc != null && !paused && wallHwnd != IntPtr.Zero && IsWindow(wallHwnd)
                    && GetParent(wallHwnd) != IntPtr.Zero;
        if (want && mouseHook == IntPtr.Zero)
        {
            RefreshDesktopHandles();
            mouseProcRef = MouseHook;
            keyProcRef = KeyHook;
            IntPtr mod = GetModuleHandleW(null);
            mouseHook = SetWindowsHookExW(WH_MOUSE_LL, mouseProcRef, mod, 0);
            keyHook = SetWindowsHookExW(WH_KEYBOARD_LL, keyProcRef, mod, 0);
            Trace("hook pasang mouse=" + mouseHook + " key=" + keyHook);
        }
        else if (!want && mouseHook != IntPtr.Zero)
        {
            RemoveHooks();
        }
    }

    static void RemoveHooks()
    {
        if (mouseHook != IntPtr.Zero) { UnhookWindowsHookEx(mouseHook); mouseHook = IntPtr.Zero; }
        if (keyHook != IntPtr.Zero) { UnhookWindowsHookEx(keyHook); keyHook = IntPtr.Zero; }
        if (inputTarget != IntPtr.Zero && mouseInside) PostMessageW(inputTarget, WM_MOUSELEAVE, IntPtr.Zero, IntPtr.Zero);
        mouseInside = false; heldButtons = 0; rightHeld = false; keyActive = false; inputTarget = IntPtr.Zero;
        Array.Clear(keyDown, 0, keyDown.Length);
        FreeRemoteBuffer();
    }

    static void RefreshDesktopHandles()
    {
        deskProgman = FindWindowW("Progman", null);
        deskView = FindWindowExW(deskProgman, IntPtr.Zero, "SHELLDLL_DefView", null);
        deskWorker = FindWindowExW(deskProgman, IntPtr.Zero, "WorkerW", null);
        if (deskView == IntPtr.Zero) deskView = FindLegacyDefView();
        deskList = deskView == IntPtr.Zero ? IntPtr.Zero : FindWindowExW(deskView, IntPtr.Zero, "SysListView32", null);
    }

    static IntPtr legacyDefView;
    static IntPtr FindLegacyDefView()
    {
        legacyDefView = IntPtr.Zero;
        EnumWindows(LegacyDefViewCb, IntPtr.Zero);
        return legacyDefView;
    }
    static bool LegacyDefViewCb(IntPtr h, IntPtr l)
    {
        IntPtr dv = FindWindowExW(h, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (dv != IntPtr.Zero) { legacyDefView = dv; return false; }
        return true;
    }

    // Chromium/Edge menerima input di jendela "Chrome_RenderWidgetHostHWND"; aplikasi lain di jendelanya sendiri.
    static IntPtr Target()
    {
        if (inputTarget != IntPtr.Zero && IsWindow(inputTarget)) return inputTarget;
        IntPtr t = FindWindowExW(wallHwnd, IntPtr.Zero, "Chrome_RenderWidgetHostHWND", null);
        inputTarget = t != IntPtr.Zero ? t : wallHwnd;
        return inputTarget;
    }

    // Apakah titik layar ini menunjuk ke desktop (tidak tertutup jendela lain)?
    static bool OverDesktop(POINT pt)
    {
        IntPtr h = WindowFromPoint(pt);
        if (h == IntPtr.Zero) return false;
        if (h == deskList || h == deskView || h == deskProgman || h == deskWorker || h == wallHwnd) return true;
        return wallHwnd != IntPtr.Zero && IsChild(wallHwnd, h);
    }

    static IntPtr ClientLParam(IntPtr target, POINT pt)
    {
        ScreenToClient(target, ref pt);
        return (IntPtr)(((pt.Y & 0xFFFF) << 16) | (pt.X & 0xFFFF));
    }

    static int ModFlags()
    {
        int f = heldButtons;
        if (GetAsyncKeyState(VK_SHIFT) < 0) f |= MK_SHIFT;
        if (GetAsyncKeyState(VK_CONTROL) < 0) f |= MK_CONTROL;
        return f;
    }

    // ---------------- Mouse ----------------
    static IntPtr MouseHook(int code, IntPtr w, IntPtr l)
    {
        try
        {
            if (code >= 0 && wallHwnd != IntPtr.Zero && !paused)
            {
                POINT pt;
                pt.X = Marshal.ReadInt32(l, 0);
                pt.Y = Marshal.ReadInt32(l, 4);
                int data = Marshal.ReadInt32(l, 8);
                if (HandleMouse((int)w.ToInt64(), pt, data)) return (IntPtr)1;
            }
        }
        catch (Exception ex) { LogError(ex); }
        return CallNextHookEx(IntPtr.Zero, code, w, l);
    }

    // true = pesan ditelan (tidak sampai ke desktop).
    static bool HandleMouse(int msg, POINT pt, int data)
    {
        switch (msg)
        {
            case WM_MOUSEMOVE:
                {
                    bool over = heldButtons != 0 || OverDesktop(pt);
                    if (over)
                    {
                        IntPtr t = Target();
                        PostMessageW(t, WM_MOUSEMOVE, (IntPtr)ModFlags(), ClientLParam(t, pt));
                        mouseInside = true;
                    }
                    else if (mouseInside)
                    {
                        PostMessageW(Target(), WM_MOUSELEAVE, IntPtr.Zero, IntPtr.Zero);
                        mouseInside = false;
                    }
                    return false; // gerakan kursor tidak pernah ditahan
                }

            case WM_LBUTTONDOWN:
            case WM_MBUTTONDOWN:
                {
                    if (heldButtons == 0 && (!OverDesktop(pt) || OverDesktopIcon(pt)))
                    {
                        // Klik di jendela lain atau di ikon desktop: biarkan, dan berhenti meneruskan ketikan.
                        keyActive = false;
                        return false;
                    }
                    IntPtr t = Target();
                    int btn = msg == WM_LBUTTONDOWN ? MK_LBUTTON : MK_MBUTTON;
                    heldButtons |= btn;
                    IntPtr lp = ClientLParam(t, pt);
                    PostMessageW(t, WM_MOUSEMOVE, (IntPtr)ModFlags(), lp);
                    PostMessageW(t, (uint)msg, (IntPtr)ModFlags(), lp);
                    mouseInside = true;
                    if (msg == WM_LBUTTONDOWN)
                    {
                        keyActive = true;
                        keyFg = GetForegroundWindow();
                    }
                    return true;
                }

            case WM_LBUTTONUP:
            case WM_MBUTTONUP:
                {
                    int btn = msg == WM_LBUTTONUP ? MK_LBUTTON : MK_MBUTTON;
                    if ((heldButtons & btn) == 0) return false;
                    heldButtons &= ~btn;
                    IntPtr t = Target();
                    PostMessageW(t, (uint)msg, (IntPtr)ModFlags(), ClientLParam(t, pt));
                    return true;
                }

            case WM_MOUSEWHEEL:
            case WM_MOUSEHWHEEL:
                {
                    if (!OverDesktop(pt)) return false;
                    int wp =(data & unchecked((int)0xFFFF0000)) | ModFlags();
                    // Dikerjakan di luar hook (lihat DeliverWheel) agar hook tetap secepat mungkin.
                    PostMessageW(hwnd, msg == WM_MOUSEWHEEL ? WM_APP_WHEEL : WM_APP_HWHEEL, (IntPtr)wp,
                                 (IntPtr)(((pt.Y & 0xFFFF) << 16) | (pt.X & 0xFFFF)));
                    return true;
                }

            case WM_RBUTTONDOWN:
                // Klik kanan = menu desktop Windows, bukan untuk wallpaper. Di Windows 11 24H2 ke atas, klik itu
                // jatuh ke Progman (lapisan ikon tidak menerima klik), sehingga menunya tidak muncul.
                // Karena itu LiteWall sendiri yang meminta lapisan ikon menampilkan menunya.
                keyActive = false;
                rightHeld = heldButtons == 0 && OverDesktop(pt) && !OverDesktopIcon(pt);
                return rightHeld;

            case WM_RBUTTONUP:
                if (!rightHeld) return false;
                rightHeld = false;
                PostMessageW(hwnd, WM_APP_CONTEXT, IntPtr.Zero, (IntPtr)(((pt.Y & 0xFFFF) << 16) | (pt.X & 0xFFFF)));
                return true;
        }
        return false;
    }

    // Roda mouse. Chromium membuang WM_MOUSEWHEEL kiriman bila jendela di titik kursor milik proses lain
    // (di desktop selalu Progman milik Explorer), jadi untuk browser roda dikirim lewat DevTools Protocol
    // (lihat Cdp.cs). Aplikasi biasa menerima WM_MOUSEWHEEL apa adanya.
    static void DeliverWheel(uint appMsg, IntPtr w, IntPtr l)
    {
        if (wallHwnd == IntPtr.Zero || paused || !IsWindow(wallHwnd)) return;
        IntPtr t = Target();
        bool vertical = appMsg == WM_APP_WHEEL;
        if (IsUrl(appPath))
        {
            POINT pt;
            pt.X = (short)(l.ToInt64() & 0xFFFF);
            pt.Y = (short)((l.ToInt64() >> 16) & 0xFFFF);
            ScreenToClient(t, ref pt);
            double scale = 1.0;
            try { uint dpi = GetDpiForWindow(t); if (dpi > 0) scale = dpi / 96.0; } catch { }
            int delta = (short)((w.ToInt64() >> 16) & 0xFFFF);
            double px = delta * 100.0 / 120.0; // 1 takik = 100 px, sama seperti Chromium
            CdpWheel(pt.X / scale, pt.Y / scale, vertical ? 0 : px, vertical ? -px : 0);
        }
        else
        {
            PostMessageW(t, vertical ? (uint)WM_MOUSEWHEEL : (uint)WM_MOUSEHWHEEL, w, l);
        }
    }

    // Menu klik kanan desktop: WM_CONTEXTMENU ke SHELLDLL_DefView memunculkan menu yang sama dengan klik kanan biasa
    // (View, Sort by, Refresh, New, Display settings, Personalize, ...).
    static void ShowDesktopMenu(IntPtr l)
    {
        if (deskView == IntPtr.Zero || !IsWindow(deskView)) RefreshDesktopHandles();
        if (deskView == IntPtr.Zero) return;
        uint pid;
        GetWindowThreadProcessId(deskView, out pid);
        AllowSetForegroundWindow((int)pid); // agar Explorer boleh memberi fokus ke menunya
        PostMessageW(deskView, WM_CONTEXTMENU, deskView, l);
    }

    // ---------------- Ikon desktop (agar tetap bisa diklik) ----------------
    static IntPtr explorerProc, remoteBuf;
    static uint explorerPid;

    static bool OverDesktopIcon(POINT pt)
    {
        if (deskList == IntPtr.Zero || !IsWindowVisible(deskList)) return false; // ikon disembunyikan
        uint pid;
        GetWindowThreadProcessId(deskList, out pid);
        if (pid != explorerPid || remoteBuf == IntPtr.Zero)
        {
            FreeRemoteBuffer();
            explorerProc = OpenProcess(PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE, false, (int)pid);
            if (explorerProc == IntPtr.Zero) return false;
            remoteBuf = VirtualAllocEx(explorerProc, IntPtr.Zero, (IntPtr)64, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
            explorerPid = pid;
            if (remoteBuf == IntPtr.Zero) return false;
        }
        ScreenToClient(deskList, ref pt);
        int[] info = { pt.X, pt.Y, 0, -1, 0, 0 }; // LVHITTESTINFO
        IntPtr written;
        if (!WriteProcessMemory(explorerProc, remoteBuf, info, (IntPtr)24, out written)) return false;
        IntPtr res;
        if (SendMessageTimeoutW(deskList, LVM_HITTEST, IntPtr.Zero, remoteBuf, SMTO_BLOCK | SMTO_ABORTIFHUNG, 150, out res) == IntPtr.Zero)
            return false;
        return res.ToInt64() >= 0;
    }

    static void FreeRemoteBuffer()
    {
        if (remoteBuf != IntPtr.Zero && explorerProc != IntPtr.Zero) VirtualFreeEx(explorerProc, remoteBuf, IntPtr.Zero, MEM_RELEASE);
        if (explorerProc != IntPtr.Zero) CloseHandle(explorerProc);
        remoteBuf = IntPtr.Zero; explorerProc = IntPtr.Zero; explorerPid = 0;
    }

    // ---------------- Keyboard ----------------
    static IntPtr KeyHook(int code, IntPtr w, IntPtr l)
    {
        try
        {
            if (code >= 0)
            {
                int msg = (int)w.ToInt64();
                int vk = Marshal.ReadInt32(l, 0), sc = Marshal.ReadInt32(l, 4), flags = Marshal.ReadInt32(l, 8);
                bool down = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
                if (keyActive && (GetForegroundWindow() != keyFg || paused || wallHwnd == IntPtr.Zero))
                    keyActive = false;
                if (keyActive && HandleKey(msg, vk & 0xFF, sc, flags, down)) return (IntPtr)1;
                if (!down) keyDown[vk & 0xFF] = false;
            }
        }
        catch (Exception ex) { LogError(ex); }
        return CallNextHookEx(IntPtr.Zero, code, w, l);
    }

    static bool HandleKey(int msg, int vk, int sc, int flags, bool down)
    {
        // Tombol sistem & pengubah tetap berjalan normal (Win, Alt+Tab, Ctrl+Shift+Esc, volume, dll).
        if (msg == WM_SYSKEYDOWN || msg == WM_SYSKEYUP || (flags & LLKHF_ALTDOWN) != 0) return false;
        if (vk == VK_LWIN || vk == VK_RWIN || vk == VK_APPS || vk == VK_SNAPSHOT) return false;
        if (vk == VK_SHIFT || vk == VK_LSHIFT || vk == VK_RSHIFT || vk == VK_CONTROL || vk == VK_LCONTROL || vk == VK_RCONTROL
            || vk == VK_MENU || vk == VK_LMENU || vk == VK_RMENU || vk == VK_CAPITAL || vk == VK_NUMLOCK || vk == VK_SCROLL)
            return false;
        if (vk >= 0xA6 && vk <= 0xB7) return false; // tombol browser/media/volume
        if (GetAsyncKeyState(VK_LWIN) < 0 || GetAsyncKeyState(VK_RWIN) < 0) return false;
        bool ctrl = GetAsyncKeyState(VK_CONTROL) < 0;
        if (ctrl && vk == VK_ESCAPE) return false;

        IntPtr t = Target();
        int lp = 1 | ((sc & 0xFF) << 16) | ((flags & LLKHF_EXTENDED) != 0 ? 1 << 24 : 0);
        if (down)
        {
            if (keyDown[vk]) lp |= 1 << 30;
            keyDown[vk] = true;
            // Huruf (WM_CHAR) dibuat sendiri oleh TranslateMessage di proses browser/aplikasi.
            PostMessageW(t, WM_KEYDOWN, (IntPtr)vk, (IntPtr)lp);
        }
        else
        {
            keyDown[vk] = false;
            lp |= (1 << 30) | unchecked((int)0x80000000);
            PostMessageW(t, WM_KEYUP, (IntPtr)vk, (IntPtr)lp);
        }
        return true;
    }

    // ---------------- Konstanta & API ----------------
    const int WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14;
    const int WM_MOUSEMOVE = 0x0200, WM_LBUTTONDOWN = 0x0201, WM_RBUTTONDOWN = 0x0204,
              WM_MBUTTONDOWN = 0x0207, WM_MBUTTONUP = 0x0208, WM_MOUSEWHEEL = 0x020A, WM_MOUSEHWHEEL = 0x020E;
    const uint WM_MOUSELEAVE = 0x02A3, WM_APP_WHEEL = 0x8002, WM_APP_HWHEEL = 0x8003, WM_APP_CONTEXT = 0x8004, WM_CONTEXTMENU = 0x007B;
    const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;
    const int MK_LBUTTON = 0x1, MK_SHIFT = 0x4, MK_CONTROL = 0x8, MK_MBUTTON = 0x10;
    const int LLKHF_EXTENDED = 0x01, LLKHF_ALTDOWN = 0x20;
    const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_CAPITAL = 0x14, VK_ESCAPE = 0x1B, VK_SNAPSHOT = 0x2C,
              VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_APPS = 0x5D, VK_NUMLOCK = 0x90, VK_SCROLL = 0x91,
              VK_LSHIFT = 0xA0, VK_RSHIFT = 0xA1, VK_LCONTROL = 0xA2, VK_RCONTROL = 0xA3, VK_LMENU = 0xA4, VK_RMENU = 0xA5;
    const uint LVM_HITTEST = 0x1012, SMTO_BLOCK = 0x1, SMTO_ABORTIFHUNG = 0x2;
    const uint PROCESS_VM_OPERATION = 0x0008, PROCESS_VM_READ = 0x0010, PROCESS_VM_WRITE = 0x0020;
    const uint MEM_COMMIT = 0x1000, MEM_RESERVE = 0x2000, MEM_RELEASE = 0x8000, PAGE_READWRITE = 0x04;

    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookExW(int id, LowLevelProc fn, IntPtr mod, uint tid);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT pt);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsChild(IntPtr parent, IntPtr h);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h, ref POINT pt);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("kernel32.dll")] static extern IntPtr VirtualAllocEx(IntPtr proc, IntPtr addr, IntPtr size, uint type, uint protect);
    [DllImport("kernel32.dll")] static extern bool VirtualFreeEx(IntPtr proc, IntPtr addr, IntPtr size, uint type);
    [DllImport("kernel32.dll")] static extern bool WriteProcessMemory(IntPtr proc, IntPtr addr, int[] buf, IntPtr size, out IntPtr written);
}

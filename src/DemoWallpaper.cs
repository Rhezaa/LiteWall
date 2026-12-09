// DemoWallpaper - contoh aplikasi wallpaper untuk menguji LiteWall.
// Gradasi warna yang bergerak pelan + jam, digambar dengan GDI (Win32 murni, tanpa WinForms).
// Catatan: di Windows 11 24H2+ jendela WinForms (.NET Framework) tidak tampil di lapisan desktop,
// jadi demo ini sengaja memakai Win32 langsung.
using System;
using System.Runtime.InteropServices;

static class DemoWallpaper
{
    delegate IntPtr WndProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    static WndProc procRef = Proc;
    static IntPtr font, fontSmall;
    static double t;

    static int Main()
    {
        IntPtr inst = GetModuleHandleW(null);
        WNDCLASSEX wc = new WNDCLASSEX();
        wc.cbSize = Marshal.SizeOf(typeof(WNDCLASSEX));
        wc.lpfnWndProc = Marshal.GetFunctionPointerForDelegate(procRef);
        wc.hInstance = inst;
        wc.lpszClassName = "DemoWallpaper";
        wc.hCursor = LoadCursorW(IntPtr.Zero, (IntPtr)32512);
        RegisterClassExW(ref wc);
        int w = GetSystemMetrics(0), h = GetSystemMetrics(1);
        IntPtr hwnd = CreateWindowExW(0, "DemoWallpaper", "DemoWallpaper", unchecked((int)0x90000000), 0, 0, w, h, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero);
        font = CreateFontW(-h / 8, 0, 0, 0, 300, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI Light");
        fontSmall = CreateFontW(-h / 45, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        SetTimer(hwnd, (IntPtr)1, 50, IntPtr.Zero); // 20 fps cukup untuk demo
        MSG msg;
        while (GetMessageW(out msg, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref msg); DispatchMessageW(ref msg); }
        return 0;
    }

    static uint Hsv(double hue, double s, double v)
    {
        hue = ((hue % 1) + 1) % 1 * 6; int i = (int)hue; double f = hue - i;
        double p = v * (1 - s), q = v * (1 - s * f), u = v * (1 - s * (1 - f)), r, g, b;
        switch (i)
        {
            case 0: r = v; g = u; b = p; break; case 1: r = q; g = v; b = p; break; case 2: r = p; g = v; b = u; break;
            case 3: r = p; g = q; b = v; break; case 4: r = u; g = p; b = v; break; default: r = v; g = p; b = q; break;
        }
        return (uint)((int)(r * 255) | ((int)(g * 255) << 8) | ((int)(b * 255) << 16));
    }

    static TRIVERTEX Vx(int x, int y, uint c)
    {
        TRIVERTEX v; v.x = x; v.y = y;
        v.r = (ushort)((c & 0xFF) << 8); v.g = (ushort)(((c >> 8) & 0xFF) << 8); v.b = (ushort)(((c >> 16) & 0xFF) << 8); v.a = 0;
        return v;
    }

    static IntPtr Proc(IntPtr h, uint m, IntPtr w, IntPtr l)
    {
        switch (m)
        {
            case 0x0113: // WM_TIMER
                t += 0.01;
                InvalidateRect(h, IntPtr.Zero, false);
                return IntPtr.Zero;
            case 0x0014: // WM_ERASEBKGND
                return (IntPtr)1;
            case 0x000F: // WM_PAINT
                {
                    PAINTSTRUCT ps;
                    IntPtr dc = BeginPaint(h, out ps);
                    RECT rc; GetClientRect(h, out rc);
                    IntPtr mem = CreateCompatibleDC(dc);
                    IntPtr bmp = CreateCompatibleBitmap(dc, rc.Right, rc.Bottom);
                    IntPtr old = SelectObject(mem, bmp);

                    uint c1 = Hsv(t * 0.3, 0.6, 0.35), c2 = Hsv(t * 0.3 + 0.35, 0.7, 0.2);
                    double a = t * 0.35;
                    int dx = (int)(Math.Cos(a) * rc.Right / 2), dy = (int)(Math.Sin(a) * rc.Bottom / 2);
                    TRIVERTEX[] v = { Vx(0, 0, c1), Vx(rc.Right, 0, dx > 0 ? c2 : c1), Vx(rc.Right, rc.Bottom, c2), Vx(0, rc.Bottom, dy > 0 ? c1 : c2) };
                    GRADIENT_TRIANGLE[] tri = { new GRADIENT_TRIANGLE { a = 0, b = 1, c = 2 }, new GRADIENT_TRIANGLE { a = 0, b = 2, c = 3 } };
                    GradientFill(mem, v, 4, tri, 2, 2);

                    SetBkMode(mem, 1);
                    SetTextColor(mem, 0xFFFFFF);
                    RECT tr = rc;
                    SelectObject(mem, font);
                    DrawTextW(mem, DateTime.Now.ToString("HH:mm:ss"), -1, ref tr, 0x1 | 0x4 | 0x20); // DT_CENTER | DT_VCENTER | DT_SINGLELINE
                    RECT br = rc; br.Top = rc.Bottom / 2 + rc.Bottom / 10;
                    SelectObject(mem, fontSmall);
                    DrawTextW(mem, "DemoWallpaper - dijalankan oleh LiteWall", -1, ref br, 0x1 | 0x20);

                    BitBlt(dc, 0, 0, rc.Right, rc.Bottom, mem, 0, 0, 0x00CC0020);
                    SelectObject(mem, old);
                    DeleteObject(bmp);
                    DeleteDC(mem);
                    EndPaint(h, ref ps);
                    return IntPtr.Zero;
                }
            case 0x0002: // WM_DESTROY
                PostQuitMessage(0);
                return IntPtr.Zero;
        }
        return DefWindowProcW(h, m, w, l);
    }

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam; public IntPtr lParam; public uint time; public POINT pt; }
    [StructLayout(LayoutKind.Sequential)]
    struct PAINTSTRUCT { public IntPtr hdc; public int fErase; public RECT rcPaint; public int fRestore, fIncUpdate; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] rgbReserved; }
    [StructLayout(LayoutKind.Sequential)] struct TRIVERTEX { public int x, y; public ushort r, g, b, a; }
    [StructLayout(LayoutKind.Sequential)] struct GRADIENT_TRIANGLE { public uint a, b, c; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASSEX
    {
        public int cbSize; public int style; public IntPtr lpfnWndProc; public int cbClsExtra; public int cbWndExtra;
        public IntPtr hInstance; public IntPtr hIcon; public IntPtr hCursor; public IntPtr hbrBackground;
        public string lpszMenuName; public string lpszClassName; public IntPtr hIconSm;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClassExW(ref WNDCLASSEX wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowExW(int ex, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] static extern IntPtr DefWindowProcW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern int GetMessageW(out MSG msg, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessageW(ref MSG msg);
    [DllImport("user32.dll")] static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")] static extern IntPtr SetTimer(IntPtr h, IntPtr id, uint ms, IntPtr fn);
    [DllImport("user32.dll")] static extern bool InvalidateRect(IntPtr h, IntPtr r, bool erase);
    [DllImport("user32.dll")] static extern IntPtr BeginPaint(IntPtr h, out PAINTSTRUCT ps);
    [DllImport("user32.dll")] static extern bool EndPaint(IntPtr h, ref PAINTSTRUCT ps);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] static extern IntPtr LoadCursorW(IntPtr inst, IntPtr name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int DrawTextW(IntPtr dc, string s, int n, ref RECT r, uint f);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string name);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] static extern int SetBkMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] static extern uint SetTextColor(IntPtr dc, uint c);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateFontW(int h, int w, int esc, int orient, int weight, uint italic, uint underline, uint strike, uint charset, uint outPrec, uint clipPrec, uint quality, uint pitch, string face);
    [DllImport("msimg32.dll")] static extern bool GradientFill(IntPtr dc, TRIVERTEX[] v, uint nv, GRADIENT_TRIANGLE[] m, uint nm, uint mode);
}

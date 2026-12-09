// LiteWall - klien DevTools Protocol mini, khusus untuk mengirim roda mouse ke wallpaper browser.
//
// Browser dijalankan dengan --remote-debugging-port=0 (port acak, hanya 127.0.0.1). Port-nya dibaca
// dari file DevToolsActivePort di folder profil LiteWall. Koneksi dibuat saat roda pertama kali
// dipakai dan dijalankan di thread terpisah supaya hook mouse tidak pernah menunggu jaringan.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

static partial class LiteWall
{
    static readonly object cdpLock = new object();
    static readonly Queue<string> cdpQueue = new Queue<string>();
    static readonly AutoResetEvent cdpSignal = new AutoResetEvent(false);
    static Thread cdpThread;
    static int cdpGeneration;   // naik setiap browser dijalankan ulang -> sambung ulang
    static int cdpId;

    static void CdpWheel(double x, double y, double dx, double dy)
    {
        string json = string.Format(CultureInfo.InvariantCulture,
            "{{\"id\":{0},\"method\":\"Input.dispatchMouseEvent\",\"params\":{{\"type\":\"mouseWheel\",\"x\":{1:0.#},\"y\":{2:0.#},\"deltaX\":{3:0.#},\"deltaY\":{4:0.#}}}}}",
            Interlocked.Increment(ref cdpId), x, y, dx, dy);
        lock (cdpLock)
        {
            if (cdpQueue.Count > 50) cdpQueue.Clear(); // browser tidak merespons: jangan menumpuk
            cdpQueue.Enqueue(json);
        }
        if (cdpThread == null)
        {
            cdpThread = new Thread(CdpLoop);
            cdpThread.IsBackground = true;
            cdpThread.Name = "LiteWall CDP";
            cdpThread.Start();
        }
        cdpSignal.Set();
    }

    static void CdpReset()
    {
        Interlocked.Increment(ref cdpGeneration);
        lock (cdpLock) cdpQueue.Clear();
    }

    static void CdpLoop()
    {
        ClientWebSocket ws = null;
        int gen = -1;
        byte[] sink = new byte[8192];
        while (true)
        {
            cdpSignal.WaitOne();
            while (true)
            {
                string msg;
                lock (cdpLock)
                {
                    if (cdpQueue.Count == 0) break;
                    msg = cdpQueue.Dequeue();
                }
                try
                {
                    if (ws == null || ws.State != WebSocketState.Open || gen != cdpGeneration)
                    {
                        if (ws != null) { try { ws.Abort(); ws.Dispose(); } catch { } ws = null; }
                        gen = cdpGeneration;
                        ws = CdpConnect();
                        if (ws == null) { lock (cdpLock) cdpQueue.Clear(); break; }
                        ClientWebSocket mine = ws;
                        // Buang semua balasan browser agar antrean jaringan tidak penuh.
                        Thread drain = new Thread(() =>
                        {
                            try
                            {
                                while (mine.State == WebSocketState.Open)
                                    mine.ReceiveAsync(new ArraySegment<byte>(sink), CancellationToken.None).Wait();
                            }
                            catch { }
                        });
                        drain.IsBackground = true;
                        drain.Start();
                    }
                    byte[] b = Encoding.UTF8.GetBytes(msg);
                    if (!ws.SendAsync(new ArraySegment<byte>(b), WebSocketMessageType.Text, true, CancellationToken.None).Wait(2000))
                    {
                        ws.Abort();
                    }
                }
                catch (Exception ex)
                {
                    Trace("cdp: " + ex.GetBaseException().Message);
                    if (ws != null) { try { ws.Abort(); } catch { } }
                }
            }
        }
    }

    static ClientWebSocket CdpConnect()
    {
        string portFile = Path.Combine(BrowserProfile(), "DevToolsActivePort");
        if (!File.Exists(portFile)) { Trace("cdp: DevToolsActivePort belum ada"); return null; }
        string port = File.ReadAllLines(portFile)[0].Trim();

        HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/json/list");
        req.Timeout = 2000;
        req.Proxy = null;
        string list;
        using (WebResponse resp = req.GetResponse())
        using (StreamReader sr = new StreamReader(resp.GetResponseStream())) list = sr.ReadToEnd();

        // Target "page" pertama = halaman wallpaper (aplikasi --app hanya punya satu tab).
        string url = null;
        foreach (Match m in Regex.Matches(list, "\\{[^{}]*\\}"))
        {
            if (!Regex.IsMatch(m.Value, "\"type\"\\s*:\\s*\"page\"")) continue;
            Match u = Regex.Match(m.Value, "\"webSocketDebuggerUrl\"\\s*:\\s*\"([^\"]+)\"");
            if (u.Success) { url = u.Groups[1].Value; break; }
        }
        if (url == null) { Trace("cdp: halaman tidak ditemukan"); return null; }

        ClientWebSocket ws = new ClientWebSocket();
        if (!ws.ConnectAsync(new Uri(url), CancellationToken.None).Wait(3000)) { ws.Abort(); return null; }
        Trace("cdp: tersambung " + url);
        return ws;
    }
}

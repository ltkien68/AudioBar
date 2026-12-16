// Thanh sóng nhạc nhỏ đặt ở góc dưới trái taskbar, đập theo âm thanh hệ thống (WASAPI loopback + FFT).
// Build (C# 5, không cần .NET SDK):  xem build.ps1
using System;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Drawing;
using System.IO;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

// ---------- chỉnh ở đây ----------
static class Cfg {
    public const int Bars = 32;                // số cột
    public const int BarW = 2, Gap = 2;         // px ở 100% DPI
    public const int Height = 16;               // px ở 100% DPI (chiều cao tối đa của cột)
    public const int OffsetX = 18;              // cách mép trái taskbar
    public static readonly Color BarColor = Color.FromArgb(255, 115, 150);
    public static readonly string IdleText = ReadName(); // chữ hiện khi không có âm thanh, đổi bằng file name.txt cạnh .exe
    static string ReadName() {
        string path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "name.txt");
        string name = System.IO.File.Exists(path) ? System.IO.File.ReadAllText(path).Trim() : "";
        return name.Length > 0 ? name : "Cihn6805";
    }
    public const double MinHz = 50, MaxHz = 14000;
    public const double FloorDb = -70, RangeDb = 60, TiltDbPerOctave = 3; // độ nhạy
}

static class Native {
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern int GetDpiForSystem();
    [DllImport("user32.dll")] public static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("shell32.dll")] public static extern int SHQueryUserNotificationState(out int state);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int W, H; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLEND { public byte Op, Flags, Alpha, Format; }
    [DllImport("user32.dll")] public static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dstDc, IntPtr dstPos, ref SIZE size, IntPtr srcDc, ref POINT srcPos, int key, ref BLEND blend, int flags);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
}

// ---------- COM: WASAPI ----------
[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCom { }

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceEnumerator {
    void EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
    void GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDevice {
    void Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    void OpenPropertyStore(int access, out IntPtr props);
    void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
}

[ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioClient {
    void Initialize(int shareMode, uint streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr format, IntPtr sessionGuid);
    void GetBufferSize(out uint frames);
    void GetStreamLatency(out long latency);
    void GetCurrentPadding(out uint padding);
    void IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
    void GetMixFormat(out IntPtr format);
    void GetDevicePeriod(out long defaultPeriod, out long minPeriod);
    void Start();
    void Stop();
    void Reset();
    void SetEventHandle(IntPtr h);
    void GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
}

[ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioCaptureClient {
    void GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePos, out ulong qpcPos);
    void ReleaseBuffer(uint frames);
    void GetNextPacketSize(out uint frames);
}

class Loopback : IDisposable {
    IAudioClient client; IAudioCaptureClient cap;
    public int Rate; int channels, bits;
    public string DeviceId;

    static IMMDevice DefaultDevice() {
        IMMDeviceEnumerator en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
        IMMDevice dev; en.GetDefaultAudioEndpoint(0 /*render*/, 1 /*multimedia*/, out dev);
        return dev;
    }
    public static string DefaultId() { string id; DefaultDevice().GetId(out id); return id; }

    public Loopback() {
        IMMDevice dev = DefaultDevice();
        dev.GetId(out DeviceId);
        Guid iid = typeof(IAudioClient).GUID; object o;
        dev.Activate(ref iid, 23, IntPtr.Zero, out o);
        client = (IAudioClient)o;
        IntPtr fmt; client.GetMixFormat(out fmt);
        channels = Marshal.ReadInt16(fmt, 2); Rate = Marshal.ReadInt32(fmt, 4); bits = Marshal.ReadInt16(fmt, 14);
        if (bits != 32 && bits != 16) throw new NotSupportedException("mix format " + bits + " bit");
        client.Initialize(0, 0x00020000 /*LOOPBACK*/, 10000000, 0, fmt, IntPtr.Zero);
        Guid cid = typeof(IAudioCaptureClient).GUID; object c;
        client.GetService(ref cid, out c);
        cap = (IAudioCaptureClient)c;
        client.Start();
    }

    // Đẩy mẫu mono mới vào ring, trả về số frame đọc được.
    public int Drain(float[] ring, ref int pos) {
        int total = 0; uint next;
        cap.GetNextPacketSize(out next);
        while (next > 0) {
            IntPtr data; uint frames, flags; ulong a, b;
            cap.GetBuffer(out data, out frames, out flags, out a, out b);
            int n = (int)frames * channels;
            float[] buf = new float[n];
            if ((flags & 2) == 0) { // 2 = SILENT
                if (bits == 32) Marshal.Copy(data, buf, 0, n);
                else { short[] s = new short[n]; Marshal.Copy(data, s, 0, n); for (int i = 0; i < n; i++) buf[i] = s[i] / 32768f; }
            }
            for (int f = 0; f < frames; f++) {
                float m = 0; for (int c = 0; c < channels; c++) m += buf[f * channels + c];
                ring[pos] = m / channels; pos = (pos + 1) % ring.Length;
            }
            total += (int)frames;
            cap.ReleaseBuffer(frames);
            cap.GetNextPacketSize(out next);
        }
        return total;
    }

    public void Dispose() {
        try { if (client != null) client.Stop(); } catch { }
        if (cap != null) Marshal.ReleaseComObject(cap);
        if (client != null) Marshal.ReleaseComObject(client);
        cap = null; client = null;
    }
}

// ---------- FFT -> các cột ----------
class Spectrum {
    const int N = 2048; // nhiều cột -> cần phân giải tần số mịn hơn
    float[] ring = new float[N]; int pos;
    double[] hann = new double[N], re = new double[N], im = new double[N];
    int[] edge = new int[Cfg.Bars + 1]; double[] tilt = new double[Cfg.Bars];
    public float[] Levels = new float[Cfg.Bars];

    public Spectrum(int rate) {
        for (int i = 0; i < N; i++) hann[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (N - 1));
        double[] f = new double[Cfg.Bars + 1];
        for (int i = 0; i <= Cfg.Bars; i++) {
            f[i] = Cfg.MinHz * Math.Pow(Cfg.MaxHz / Cfg.MinHz, (double)i / Cfg.Bars);
            edge[i] = Math.Max(1, (int)(f[i] * N / rate));
        }
        for (int i = 0; i < Cfg.Bars; i++) {
            if (edge[i + 1] <= edge[i]) edge[i + 1] = edge[i] + 1;
            tilt[i] = Cfg.TiltDbPerOctave * Math.Log(Math.Sqrt(f[i] * f[i + 1]) / 100.0, 2);
        }
    }

    public void Update(Loopback lb) {
        int got = lb.Drain(ring, ref pos);
        float[] target = new float[Cfg.Bars];
        if (got > 0) {
            for (int i = 0; i < N; i++) { re[i] = ring[(pos + i) % N] * hann[i]; im[i] = 0; }
            Fft(re, im);
            for (int b = 0; b < Cfg.Bars; b++) {
                double m = 0;
                for (int k = edge[b]; k < edge[b + 1] && k < N / 2; k++)
                    m = Math.Max(m, Math.Sqrt(re[k] * re[k] + im[k] * im[k]) / (N / 4.0)); // 1.0 = sin full-scale
                double db = 20 * Math.Log10(m + 1e-9);
                double lv = (db - Cfg.FloorDb + tilt[b]) / Cfg.RangeDb;
                target[b] = (float)Math.Max(0, Math.Min(1, lv));
            }
        }
        for (int b = 0; b < Cfg.Bars; b++) { // lên mượt, xuống êm
            float cur = Levels[b];
            Levels[b] = target[b] > cur ? cur + (target[b] - cur) * 0.37f : Math.Max(target[b], cur * 0.94f);
        }
    }

    static void Fft(double[] re, double[] im) {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++) {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
        }
        for (int len = 2; len <= n; len <<= 1) {
            double ang = -2 * Math.PI / len, wr = Math.Cos(ang), wi = Math.Sin(ang);
            for (int i = 0; i < n; i += len) {
                double cr = 1, ci = 0;
                for (int k = 0; k < len / 2; k++) {
                    int a = i + k, b = i + k + len / 2;
                    double xr = re[b] * cr - im[b] * ci, xi = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - xr; im[b] = im[a] - xi; re[a] += xr; im[a] += xi;
                    double ncr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = ncr;
                }
            }
        }
    }
}

// ---------- màu theo ảnh bìa / thumbnail ----------
static class SongColor {
    public static volatile int Argb = Cfg.BarColor.ToArgb();

    public static void Start() {
        Thread th = new Thread(delegate () {
            while (true) {
                try { Argb = Read().ToArgb(); } catch { Argb = Cfg.BarColor.ToArgb(); }
                Thread.Sleep(1000);
            }
        });
        th.IsBackground = true; th.Start(); // luồng riêng để việc đọc ảnh không làm khựng hoạt ảnh
    }

    // Màu nổi bật của ảnh bìa / thumbnail nguồn đang phát (ưu tiên Spotify); không có ảnh -> Cfg.BarColor.
    public static Color Read() {
        var mgr = Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
        GlobalSystemMediaTransportControlsSession pick = null;
        foreach (var session in mgr.GetSessions()) {
            if (session.GetPlaybackInfo().PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) continue;
            if (pick == null || session.SourceAppUserModelId.IndexOf("Spotify", StringComparison.OrdinalIgnoreCase) >= 0) pick = session;
        }
        if (pick != null) {
            var props = Wait(pick.TryGetMediaPropertiesAsync());
            if (props.Thumbnail != null)
                using (var ras = Wait(props.Thumbnail.OpenReadAsync()))
                using (DataReader reader = new DataReader(ras)) {
                    byte[] bytes = new byte[Wait(reader.LoadAsync((uint)ras.Size))];
                    reader.ReadBytes(bytes);
                    using (MemoryStream st = new MemoryStream(bytes))
                    using (Bitmap img = new Bitmap(st)) return Dominant(img);
                }
        }
        return Cfg.BarColor;
    }

    // Chờ API bất đồng bộ của Windows (trình biên dịch C# 5 không có sẵn AsTask cho winmd).
    public static T Wait<T>(IAsyncOperation<T> op) {
        for (int i = 0; op.Status == AsyncStatus.Started; i++) {
            if (i > 600) throw new TimeoutException(); // ~3 s
            Thread.Sleep(5);
        }
        return op.GetResults();
    }

    // Chia 12 nhóm sắc độ, lấy nhóm đậm màu nhất rồi làm sáng cho nổi trên taskbar tối.
    static Color Dominant(Bitmap img) {
        double[] w = new double[12], r = new double[12], g = new double[12], b = new double[12];
        using (Bitmap small = new Bitmap(img, 32, 32))
            for (int y = 0; y < 26; y++) // bỏ dải đáy vì Spotify chèn logo xanh ở đó
                for (int x = 0; x < 32; x++) {
                    Color c = small.GetPixel(x, y);
                    int hi = Math.Max(c.R, Math.Max(c.G, c.B)), lo = Math.Min(c.R, Math.Min(c.G, c.B));
                    if (hi == 0) continue;
                    double sat = (hi - lo) / (double)hi, weight = sat * sat * hi / 255.0;
                    if (weight < 0.05) continue;
                    int k = (int)(c.GetHue() / 30) % 12;
                    w[k] += weight; r[k] += c.R * weight; g[k] += c.G * weight; b[k] += c.B * weight;
                }
        int best = 0;
        for (int k = 1; k < 12; k++) if (w[k] > w[best]) best = k;
        if (w[best] < 3) return Color.FromArgb(230, 230, 230); // bìa đen trắng
        double rr = r[best] / w[best], gg = g[best] / w[best], bb = b[best] / w[best];
        double up = 255 / Math.Max(rr, Math.Max(gg, bb));
        return Color.FromArgb(Light(rr * up), Light(gg * up), Light(bb * up));
    }
    static int Light(double v) { return (int)Math.Min(255, v * 0.8 + 255 * 0.2); }
}

// ---------- cửa sổ overlay ----------
class BarForm : Form {
    const int MiniW = 3, MiniGap = 2, TextGap = 10, MaxTextW = 560, BoxH = 28;
    const int MiniTotal = 4 * MiniW + 3 * MiniGap;

    float S = Native.GetDpiForSystem() / 96f;
    Loopback lb; Spectrum sp; string devId;
    DateTime retryAt = DateTime.MinValue, lastDevCheck = DateTime.MinValue, lastPlace = DateTime.MinValue, lastTitle = DateTime.MinValue;
    Font font = UiFont(10.5f);
    string title = ""; float textW;
    float t;                    // 0 = thanh đầy đủ, 1 = viên thuốc có tên bài
    int winX, winY;

    public BarForm() {
        FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false; TopMost = true; DoubleBuffered = true;
        System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer(); timer.Interval = 15; timer.Tick += delegate { Tick(); }; timer.Start();
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams {
        get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x80 | 0x08000000 | 0x20 | 0x80000; return cp; } // TOOLWINDOW|NOACTIVATE|TRANSPARENT(click-through)|LAYERED
    }

    static Font UiFont(float pt) { // font giao diện Windows 11, máy không có thì dùng Segoe UI
        Font f = new Font("Segoe UI Variable Text", pt);
        return f.Name == "Segoe UI Variable Text" ? f : new Font("Segoe UI", pt);
    }

    const TextFormatFlags TextFlags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
    Bitmap textImg;

    // Vẽ bằng GDI (nét như chữ Windows) trắng trên đen rồi lấy độ sáng làm độ trong suốt, vì GDI không vẽ được lên nền trong.
    static Bitmap TextImage(string text, Font font, int width, int height) {
        Bitmap img = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(img)) {
            g.Clear(Color.Black);
            TextRenderer.DrawText(g, text, font, new Rectangle(0, 0, width, height), Color.White, Color.Black,
                TextFlags | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++) {
                Color c = img.GetPixel(x, y);
                img.SetPixel(x, y, Color.FromArgb((c.R + c.G + c.B) / 3, 255, 255, 255));
            }
        return img;
    }

    // Chữ lúc im lặng: ảnh chữ + các đoạn dọc rộng 1px của nó để các cột "bay" vào.
    Bitmap idleImg;
    System.Collections.Generic.List<Rectangle> runs = new System.Collections.Generic.List<Rectangle>();
    float idle; DateTime lastSound = DateTime.MinValue;

    void BuildIdleText() {
        using (Font big = new Font(font.FontFamily, 12f, FontStyle.Bold)) {
            int w = TextRenderer.MeasureText(Cfg.IdleText, big, Size.Empty, TextFlags).Width;
            idleImg = TextImage(Cfg.IdleText, big, w, (int)(BoxH * S));
        }
        for (int x = 0; x < idleImg.Width; x++)
            for (int y = 0, start = -1; y <= idleImg.Height; y++) {
                bool on = y < idleImg.Height && idleImg.GetPixel(x, y).A >= 110;
                if (on && start < 0) start = y;
                if (!on && start >= 0) { runs.Add(new Rectangle(x, start, 1, y - start)); start = -1; }
            }
    }

    float BarsW { get { return (Cfg.Bars * (Cfg.BarW + Cfg.Gap) - Cfg.Gap) * S; } }
    float ExpandedW { get { return (MiniTotal + TextGap) * S + textW; } }

    void Tick() {
        UpdateAudio();
        Place();
        Hover();
        if (Visible) Render();
    }

    // Cửa sổ cho bấm xuyên qua nên không có sự kiện chuột -> tự hỏi vị trí con trỏ.
    void Hover() {
        float width = t > 0.5f ? ExpandedW : BarsW;
        bool over = Visible && new Rectangle(winX, winY, (int)width, (int)(BoxH * S)).Contains(Cursor.Position);
        if (over && (DateTime.Now - lastTitle).TotalSeconds > 1) {
            lastTitle = DateTime.Now;
            string now = NowPlaying();
            if (now != title || textImg == null) {
                title = now;
                int measured = TextRenderer.MeasureText(title, font, Size.Empty, TextFlags).Width;
                textW = Math.Min((int)(MaxTextW * S), measured);
                if (textImg != null) textImg.Dispose();
                textImg = TextImage(title, font, (int)textW, (int)(BoxH * S));
            }
        }
        t += ((over ? 1f : 0f) - t) * 0.16f; // trượt êm
        if (t < 0.002f) t = 0;
    }

    // Spotify: tiêu đề cửa sổ là "Ca sĩ - Tên bài", chỉ lấy tên bài. YouTube: tiêu đề tab đang mở.
    static string NowPlaying() {
        foreach (Process p in Process.GetProcessesByName("Spotify")) {
            string s = p.MainWindowTitle; int i = s.IndexOf(" - ");
            if (i > 0) return s.Substring(i + 3);
        }
        foreach (Process p in Process.GetProcesses()) {
            string s = p.MainWindowTitle; int i = s.LastIndexOf(" - YouTube");
            if (i > 0) return s.Substring(0, i);
        }
        return "Không có bài đang phát";
    }

    void UpdateAudio() {
        DateTime now = DateTime.Now;
        try {
            if (lb != null && (now - lastDevCheck).TotalSeconds > 3) { // đổi loa/tai nghe -> mở lại
                lastDevCheck = now;
                if (Loopback.DefaultId() != devId) { lb.Dispose(); lb = null; }
            }
            if (lb == null && now >= retryAt) {
                lb = new Loopback(); devId = lb.DeviceId; sp = new Spectrum(lb.Rate); lastDevCheck = now;
            }
            if (lb != null) sp.Update(lb);
        } catch {
            if (lb != null) { try { lb.Dispose(); } catch { } lb = null; }
            retryAt = now.AddSeconds(2);
        }
    }

    void Place() {
        int state; // ẩn khi có app toàn màn hình (video, game)
        bool full = Native.SHQueryUserNotificationState(out state) == 0 && (state == 2 || state == 3 || state == 4);
        if (full) { if (Visible) Hide(); return; }
        if (!Visible) Show();
        if ((DateTime.Now - lastPlace).TotalMilliseconds < 500) return;
        lastPlace = DateTime.Now;
        IntPtr tb = Native.FindWindow("Shell_TrayWnd", null);
        Native.RECT r;
        if (tb == IntPtr.Zero || !Native.GetWindowRect(tb, out r)) return;
        int w = WinW, h = (int)(BoxH * S);
        winX = r.Left + (int)(Cfg.OffsetX * S); winY = r.Top + ((r.Bottom - r.Top) - h) / 2;
        Native.SetWindowPos(Handle, (IntPtr)(-1), winX, winY, w, h, 0x0010 | 0x0040 | 0x0001); // NOACTIVATE|SHOWWINDOW|NOSIZE (Render đặt kích thước)
    }

    int WinW { get { return (int)Math.Max(BarsW, (MiniTotal + TextGap + MaxTextW) * S) + 2; } }
    Bitmap canvas;
    float red = Cfg.BarColor.R, green = Cfg.BarColor.G, blue = Cfg.BarColor.B; // màu cột hiện tại, đổi từ từ

    // Cửa sổ layered theo từng pixel alpha: chữ mượt, không cần nền.
    void Render() {
        if (canvas == null) canvas = new Bitmap(WinW, (int)(BoxH * S), PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(canvas)) { g.Clear(Color.Transparent); Draw(g); }
        IntPtr dc = Native.CreateCompatibleDC(IntPtr.Zero), bmp = canvas.GetHbitmap(Color.FromArgb(0));
        IntPtr old = Native.SelectObject(dc, bmp);
        Native.SIZE size = new Native.SIZE(); size.W = canvas.Width; size.H = canvas.Height;
        Native.POINT src = new Native.POINT();
        Native.BLEND blend = new Native.BLEND(); blend.Alpha = 255; blend.Format = 1; // AC_SRC_ALPHA
        Native.UpdateLayeredWindow(Handle, IntPtr.Zero, IntPtr.Zero, ref size, dc, ref src, 0, ref blend, 2);
        Native.SelectObject(dc, old); Native.DeleteObject(bmp); Native.DeleteDC(dc);
    }

    static float Lerp(float a, float b, float k) { return a + (b - a) * k; }

    void Draw(Graphics g) {
        if (sp == null) return;
        float k = t * t * (3 - 2 * t); // smoothstep
        float H = BoxH * S, max = Cfg.Height * S, min = Math.Max(2, 2 * S), bottom = (H + max) / 2;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        float[] group = new float[4];
        for (int i = 0; i < Cfg.Bars; i++) group[i * 4 / Cfg.Bars] = Math.Max(group[i * 4 / Cfg.Bars], sp.Levels[i]);

        Color want = Color.FromArgb(SongColor.Argb);
        red += (want.R - red) * 0.05f; green += (want.G - green) * 0.05f; blue += (want.B - blue) * 0.05f;
        Color color = Color.FromArgb((int)Math.Round(red), (int)Math.Round(green), (int)Math.Round(blue));
        RectangleF[] bars = new RectangleF[Cfg.Bars];
        for (int i = 0; i < Cfg.Bars; i++) { // mỗi cột trượt dần về 1 trong 4 cột nhỏ khi hover
            int j = i * 4 / Cfg.Bars;
            float h0 = Math.Max(min, sp.Levels[i] * max), h1 = Math.Max(3 * S, group[j] * 14 * S);
            float x = Lerp(i * (Cfg.BarW + Cfg.Gap) * S, j * (MiniW + MiniGap) * S, k);
            float w = Lerp(Cfg.BarW * S, MiniW * S, k);
            float h = Lerp(h0, h1, k), y = Lerp(bottom - h0, (H - h1) / 2, k);
            bars[i] = new RectangleF(x, y, w, h);
        }

        // Im lặng hơn 2 s -> ghép thành chữ; có tiếng -> gom lại thành cột.
        float peak = 0; foreach (float v in sp.Levels) peak = Math.Max(peak, v);
        if (peak > 0.05f) lastSound = DateTime.Now;
        bool quiet = (DateTime.Now - lastSound).TotalSeconds > 2;
        idle += ((quiet ? 1f : 0f) - idle) * (quiet ? 0.07f : 0.18f);
        float m = idle < 0.002f ? 0 : idle * idle * (3 - 2 * idle) * (1 - k); // hover thì ưu tiên hiện tên bài

        if (m <= 0) {
            using (SolidBrush br = new SolidBrush(color))
                foreach (RectangleF bar in bars) g.FillRectangle(br, bar);
        } else {
            if (idleImg == null) BuildIdleText();
            float crisp = Math.Max(0, (m - 0.85f) / 0.15f); // cuối hoạt ảnh đổi sang chữ nét
            using (SolidBrush br = new SolidBrush(Color.FromArgb((int)(255 * (1 - crisp)), color)))
                foreach (Rectangle r in runs) {
                    RectangleF from = bars[r.X * Cfg.Bars / idleImg.Width];
                    g.FillRectangle(br, Lerp(from.X, r.X, m), Lerp(from.Y, r.Y, m), Lerp(from.Width, 1, m), Lerp(from.Height, r.Height, m));
                }
            if (crisp > 0) DrawTinted(g, idleImg, 0, color, crisp);
        }
        float show = Math.Max(0, (k - 0.7f) / 0.3f); // chữ hiện sau khi cột đã gom
        if (show <= 0 || textImg == null) return;
        float tx = (MiniTotal + TextGap) * S;
        g.SetClip(new RectangleF(tx, 0, textW * show, H)); // chữ trượt ra dần
        g.InterpolationMode = InterpolationMode.NearestNeighbor; // chép đúng từng pixel, không làm nhòe
        DrawTinted(g, textImg, (int)tx, Color.White, show);
    }

    // Vẽ ảnh chữ trắng, nhuộm màu và làm mờ theo alpha.
    static void DrawTinted(Graphics g, Bitmap img, int x, Color c, float alpha) {
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        ColorMatrix cm = new ColorMatrix(); cm.Matrix00 = c.R / 255f; cm.Matrix11 = c.G / 255f; cm.Matrix22 = c.B / 255f; cm.Matrix33 = alpha;
        using (ImageAttributes attr = new ImageAttributes()) {
            attr.SetColorMatrix(cm);
            g.DrawImage(img, new Rectangle(x, 0, img.Width, img.Height), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, attr);
        }
    }
}
static class Program {
    [STAThread]
    static void Main(string[] args) {
        Native.SetProcessDPIAware();
        if (args.Length > 0 && args[0] == "--selftest") { SelfTest(); return; }
        if (args.Length > 0 && args[0] == "--color") { // chạy ở luồng MTA như khi app thật đọc màu
            Thread th = new Thread(ColorTest); th.Start(); th.Join(); return;
        }
        bool created;
        Mutex m = new Mutex(true, "AudioBarsTaskbar", out created);
        if (!created) return;
        Application.EnableVisualStyles();
        SongColor.Start();
        Application.Run(new BarForm());
        GC.KeepAlive(m);
    }

    // Ghi các phiên media và màu lấy được vào color.txt.
    static void ColorTest() {
        string outPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "color.txt");
        try {
            var mgr = SongColor.Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
            string text = "";
            foreach (var x in mgr.GetSessions()) text += x.SourceAppUserModelId + " " + x.GetPlaybackInfo().PlaybackStatus + "\r\n";
            Color c = SongColor.Read();
            File.WriteAllText(outPath, text + "color=" + c.R + "," + c.G + "," + c.B);
        } catch (Exception ex) { File.WriteAllText(outPath, "ERROR " + ex); }
    }

    // Ghi mức lớn nhất mỗi cột trong 4 giây vào selftest.txt (để kiểm tra không cần nhìn màn hình).
    static void SelfTest() {
        string outPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selftest.txt");
        try {
            Loopback lb = new Loopback(); Spectrum sp = new Spectrum(lb.Rate);
            System.Collections.Generic.List<float[]> act = new System.Collections.Generic.List<float[]>(); int frames = 0;
            DateTime end = DateTime.Now.AddSeconds(4);
            while (DateTime.Now < end) {
                sp.Update(lb);
                float sum = 0; foreach (float v in sp.Levels) sum += v;
                if (sum > 0.3f) act.Add((float[])sp.Levels.Clone());
                Thread.Sleep(30); frames++;
            }
            float[] med = new float[Cfg.Bars]; // trung vị các tick đang có âm, bỏ qua tiếng "click" đầu/cuối
            for (int i = 0; i < Cfg.Bars; i++) {
                float[] col = new float[act.Count];
                for (int k = 0; k < act.Count; k++) col[k] = act[k][i];
                Array.Sort(col); med[i] = col.Length > 0 ? col[col.Length / 2] : 0;
            }
            File.WriteAllText(outPath, "rate=" + lb.Rate + " ticks=" + frames + " active=" + act.Count + "\r\n" + string.Join(" ", Array.ConvertAll(med, delegate (float v) { return v.ToString("0.00"); })));
        } catch (Exception ex) { File.WriteAllText(outPath, "ERROR " + ex); }
    }
}

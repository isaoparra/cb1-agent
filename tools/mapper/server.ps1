# Interactive PXN-CB1 mapper: Raw Input plus a local web server.
# Usage: powershell -ExecutionPolicy Bypass -File server.ps1   -> opens http://localhost:8765/
# The page shows cb1.svg, a technical drawing of the CB1.
param([int]$Port = 8765, [switch]$NoBrowser)
$src = @"
using System; using System.IO; using System.Text; using System.Threading; using System.Collections.Generic;
using System.Net; using System.Runtime.InteropServices; using System.Windows.Forms;

public class CB1Input : NativeWindow {
  [StructLayout(LayoutKind.Sequential)] struct RAWINPUTDEVICE { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }
  [StructLayout(LayoutKind.Sequential)] struct RAWINPUTHEADER { public uint Type, Size; public IntPtr Device, wParam; }
  [DllImport("user32.dll", SetLastError=true)] static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] d, uint n, uint size);
  [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr h, uint cmd, IntPtr data, ref uint size, uint hsize);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern uint GetRawInputDeviceInfo(IntPtr dev, uint cmd, IntPtr data, ref uint size);
  [DllImport("hid.dll")] static extern int HidP_GetUsages(int type, ushort page, ushort link, [Out] ushort[] list, ref uint len, IntPtr pp, IntPtr report, uint reportLen);
  [DllImport("hid.dll")] static extern int HidP_GetUsageValue(int type, ushort page, ushort link, ushort usage, out uint val, IntPtr pp, IntPtr report, uint reportLen);
  const int OK = 0x00110000;

  public static List<string> Events = new List<string>();
  static int seq = 0;
  Dictionary<IntPtr,string> names = new Dictionary<IntPtr,string>();
  Dictionary<IntPtr,IntPtr> pps = new Dictionary<IntPtr,IntPtr>();
  Dictionary<string,HashSet<ushort>> prevBtn = new Dictionary<string,HashSet<ushort>>();
  uint prevHat = 0;

  static void Emit(string control) {
    lock (Events) { seq++; Events.Add("{\"seq\":" + seq + ",\"control\":\"" + control + "\"}"); if (Events.Count > 200) Events.RemoveAt(0); }
    Console.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff") + "  " + control);
  }

  public static void Start() {
    Thread t = new Thread(delegate() {
      CB1Input m = new CB1Input(); m.CreateHandle(new CreateParams());
      RAWINPUTDEVICE[] d = new RAWINPUTDEVICE[2];
      d[0].UsagePage = 1; d[0].Usage = 4; d[0].Flags = 0x100; d[0].Target = m.Handle;
      d[1].UsagePage = 1; d[1].Usage = 5; d[1].Flags = 0x100; d[1].Target = m.Handle;
      if (!RegisterRawInputDevices(d, 2, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)))) Console.WriteLine("ERROR RegisterRawInputDevices");
      Application.Run();
    });
    t.IsBackground = true; t.SetApartmentState(ApartmentState.STA); t.Start();
  }

  protected override void WndProc(ref Message msg) {
    if (msg.Msg == 0x00FF) { try { OnInput(msg.LParam); } catch (Exception e) { Console.WriteLine("EXC " + e.Message); } }
    base.WndProc(ref msg);
  }
  string Name(IntPtr d) {
    string n; if (names.TryGetValue(d, out n)) return n;
    uint sz = 0; GetRawInputDeviceInfo(d, 0x20000007, IntPtr.Zero, ref sz);
    IntPtr p = Marshal.AllocHGlobal((int)sz * 2 + 2); GetRawInputDeviceInfo(d, 0x20000007, p, ref sz);
    n = (Marshal.PtrToStringUni(p) ?? "").ToUpperInvariant(); Marshal.FreeHGlobal(p); names[d] = n; return n;
  }
  IntPtr Pre(IntPtr d) {
    IntPtr p; if (pps.TryGetValue(d, out p)) return p;
    uint sz = 0; GetRawInputDeviceInfo(d, 0x20000005, IntPtr.Zero, ref sz);
    p = Marshal.AllocHGlobal((int)sz); GetRawInputDeviceInfo(d, 0x20000005, p, ref sz); pps[d] = p; return p;
  }
  void OnInput(IntPtr h) {
    uint hs = (uint)Marshal.SizeOf(typeof(RAWINPUTHEADER)), size = 0;
    GetRawInputData(h, 0x10000003, IntPtr.Zero, ref size, hs);
    IntPtr buf = Marshal.AllocHGlobal((int)size);
    try {
      if (GetRawInputData(h, 0x10000003, buf, ref size, hs) != size) return;
      RAWINPUTHEADER hdr = (RAWINPUTHEADER)Marshal.PtrToStructure(buf, typeof(RAWINPUTHEADER));
      if (hdr.Type != 2 || !Name(hdr.Device).Contains("VID_36E6")) return;
      IntPtr body = IntPtr.Add(buf, (int)hs);
      int sz = Marshal.ReadInt32(body, 0), cnt = Marshal.ReadInt32(body, 4);
      IntPtr pp = Pre(hdr.Device);
      for (int i = 0; i < cnt; i++) Report(hdr.Device, IntPtr.Add(body, 8 + i * sz), sz, pp);
    } finally { Marshal.FreeHGlobal(buf); }
  }
  void Report(IntPtr dev, IntPtr rep, int sz, IntPtr pp) {
    if (Marshal.ReadByte(rep) != 1) return;
    string key = dev.ToString();
    ushort[] list = new ushort[64]; uint len = 64;
    if (HidP_GetUsages(0, 9, 0, list, ref len, pp, rep, (uint)sz) != OK) return;
    HashSet<ushort> now = new HashSet<ushort>(); for (uint k = 0; k < len; k++) now.Add(list[k]);
    HashSet<ushort> prev; if (!prevBtn.TryGetValue(key, out prev)) prev = new HashSet<ushort>();
    foreach (ushort x in now) if (!prev.Contains(x)) Emit("btn" + x);
    prevBtn[key] = now;
    uint v;
    if (HidP_GetUsageValue(0, 1, 0, 0x39, out v, pp, rep, (uint)sz) == OK) {
      if (v != prevHat && v >= 1 && v <= 8) Emit("hat" + v);
      prevHat = v;
    }
  }
}

public static class CB1Server {
  public static void Run(int port, string root) {
    HttpListener l = new HttpListener(); l.Prefixes.Add("http://localhost:" + port + "/"); l.Start();
    Console.WriteLine("Mapper ready at http://localhost:" + port + "/  (Ctrl+C to quit)");
    string mapFile = Path.Combine(root, "..", "cb1-map.json");
    while (true) {
      HttpListenerContext c = l.GetContext();
      try {
        string p = c.Request.Url.AbsolutePath; byte[] outb; string type = "application/json";
        if (p == "/events") {
          int since = 0; int.TryParse(c.Request.QueryString["since"] ?? "0", out since);
          StringBuilder sb = new StringBuilder("[");
          lock (CB1Input.Events) { bool first = true; foreach (string e in CB1Input.Events) {
            int s = int.Parse(e.Substring(7, e.IndexOf(',') - 7)); if (s <= since) continue;
            if (!first) sb.Append(','); sb.Append(e); first = false; } }
          outb = Encoding.UTF8.GetBytes(sb.Append(']').ToString());
        } else if (p == "/map" && c.Request.HttpMethod == "POST") {
          string body = new StreamReader(c.Request.InputStream, Encoding.UTF8).ReadToEnd();
          File.WriteAllText(mapFile, body, new UTF8Encoding(false)); outb = Encoding.UTF8.GetBytes("{\"ok\":true}");
        } else if (p == "/map") {
          outb = File.Exists(mapFile) ? File.ReadAllBytes(mapFile) : Encoding.UTF8.GetBytes("[]");
        } else if (p == "/cb1.svg") { outb = File.ReadAllBytes(Path.Combine(root, "cb1.svg")); type = "image/svg+xml"; }
        else if (p == "/") { outb = File.ReadAllBytes(Path.Combine(root, "index.html")); type = "text/html; charset=utf-8"; }
        else { c.Response.StatusCode = 404; outb = new byte[0]; }
        c.Response.ContentType = type; c.Response.AddHeader("Cache-Control", "no-store");
        c.Response.OutputStream.Write(outb, 0, outb.Length);
      } catch (Exception e) { Console.WriteLine("HTTP EXC " + e.Message); }
      finally { c.Response.Close(); }
    }
  }
}
"@
Add-Type -TypeDefinition $src -ReferencedAssemblies System.Windows.Forms
[CB1Input]::Start()
if (-not $NoBrowser) { Start-Process "http://localhost:$Port/" }
[CB1Server]::Run($Port, $PSScriptRoot)

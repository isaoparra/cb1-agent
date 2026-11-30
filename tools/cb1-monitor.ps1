# Live monitor for the PXN-CB1 (VID_36E6 PID_8001) via Raw Input.
# Usage: powershell -ExecutionPolicy Bypass -File cb1-monitor.ps1 [-Seconds 600] [-Log cb1-monitor.log]
param([int]$Seconds = 600, [string]$Log = "$PSScriptRoot\cb1-monitor.log")
$src = @"
using System; using System.IO; using System.Text; using System.Collections.Generic;
using System.Runtime.InteropServices; using System.Windows.Forms;
public class CB1Mon : NativeWindow {
  [StructLayout(LayoutKind.Sequential)] struct RAWINPUTDEVICE { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }
  [StructLayout(LayoutKind.Sequential)] struct RAWINPUTHEADER { public uint Type, Size; public IntPtr Device, wParam; }
  [DllImport("user32.dll", SetLastError=true)] static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] d, uint n, uint size);
  [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr h, uint cmd, IntPtr data, ref uint size, uint hsize);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern uint GetRawInputDeviceInfo(IntPtr dev, uint cmd, IntPtr data, ref uint size);
  [DllImport("hid.dll")] static extern int HidP_GetUsages(int type, ushort page, ushort link, [Out] ushort[] list, ref uint len, IntPtr pp, IntPtr report, uint reportLen);
  [DllImport("hid.dll")] static extern int HidP_GetUsageValue(int type, ushort page, ushort link, ushort usage, out uint val, IntPtr pp, IntPtr report, uint reportLen);
  const int OK = 0x00110000;
  static StreamWriter log;
  Dictionary<IntPtr,string> names = new Dictionary<IntPtr,string>();
  Dictionary<IntPtr,IntPtr> pps = new Dictionary<IntPtr,IntPtr>();
  Dictionary<string,HashSet<ushort>> prevBtn = new Dictionary<string,HashSet<ushort>>();
  Dictionary<string,uint> prevHat = new Dictionary<string,uint>();
  Dictionary<string,string> prevRaw = new Dictionary<string,string>();
  HashSet<ushort> keysDown = new HashSet<ushort>();

  static void Out(string s) { string l = DateTime.Now.ToString("HH:mm:ss.fff") + "  " + s; Console.WriteLine(l); if (log != null) log.WriteLine(l); }

  public static void Run(string path, int secs) {
    log = new StreamWriter(path, false, new UTF8Encoding(false)); log.AutoFlush = true;
    CB1Mon m = new CB1Mon(); m.CreateHandle(new CreateParams());
    ushort[,] u = { {1,6}, {0x0C,1}, {1,4}, {1,5} };
    RAWINPUTDEVICE[] d = new RAWINPUTDEVICE[4];
    for (int i = 0; i < 4; i++) { d[i].UsagePage = u[i,0]; d[i].Usage = u[i,1]; d[i].Flags = 0x100; d[i].Target = m.Handle; }
    if (!RegisterRawInputDevices(d, 4, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)))) { Out("ERROR RegisterRawInputDevices " + Marshal.GetLastWin32Error()); return; }
    Out("Listening to the PXN-CB1 for " + secs + " s...");
    System.Windows.Forms.Timer t = new System.Windows.Forms.Timer(); t.Interval = secs * 1000;
    t.Tick += delegate { Application.ExitThread(); }; t.Start();
    Application.Run();
    Out("Done."); log.Close();
  }

  protected override void WndProc(ref Message msg) {
    if (msg.Msg == 0x00FF) { try { OnInput(msg.LParam); } catch (Exception e) { Out("EXC " + e.Message); } }
    base.WndProc(ref msg);
  }

  string Name(IntPtr d) {
    string n; if (names.TryGetValue(d, out n)) return n;
    uint sz = 0; GetRawInputDeviceInfo(d, 0x20000007, IntPtr.Zero, ref sz);
    IntPtr p = Marshal.AllocHGlobal((int)sz * 2 + 2); GetRawInputDeviceInfo(d, 0x20000007, p, ref sz);
    n = Marshal.PtrToStringUni(p) ?? ""; Marshal.FreeHGlobal(p); names[d] = n; return n;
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
      string name = Name(hdr.Device).ToUpperInvariant();
      if (!name.Contains("VID_36E6")) return;
      IntPtr body = IntPtr.Add(buf, (int)hs);
      if (hdr.Type == 1) {
        ushort make = (ushort)Marshal.ReadInt16(body, 0), flags = (ushort)Marshal.ReadInt16(body, 2), vk = (ushort)Marshal.ReadInt16(body, 6);
        bool up = (flags & 1) != 0;
        if (up) keysDown.Remove(vk); else if (!keysDown.Add(vk)) return;
        Out(String.Format("KEYBOARD {0,-4} vk=0x{1:X2} ({2}) scan=0x{3:X2}{4}", up ? "UP" : "DOWN", vk, (Keys)vk, make, (flags & 2) != 0 ? " E0" : ""));
      } else if (hdr.Type == 2) {
        string col = name.Contains("COL02") ? "MEDIA" : "GAMEPAD";
        int sz = Marshal.ReadInt32(body, 0), cnt = Marshal.ReadInt32(body, 4);
        IntPtr pp = Pre(hdr.Device);
        for (int i = 0; i < cnt; i++) Report(hdr.Device, col, IntPtr.Add(body, 8 + i * sz), sz, pp);
      }
    } finally { Marshal.FreeHGlobal(buf); }
  }

  void Report(IntPtr dev, string col, IntPtr rep, int sz, IntPtr pp) {
    byte[] b = new byte[sz]; Marshal.Copy(rep, b, 0, sz);
    string key = dev.ToString() + ":" + b[0];
    ushort page = col == "MEDIA" ? (ushort)0x0C : (ushort)0x09;
    ushort[] list = new ushort[64]; uint len = 64;
    if (HidP_GetUsages(0, page, 0, list, ref len, pp, rep, (uint)sz) == OK) {
      HashSet<ushort> now = new HashSet<ushort>(); for (uint k = 0; k < len; k++) now.Add(list[k]);
      HashSet<ushort> prev; if (!prevBtn.TryGetValue(key, out prev)) prev = new HashSet<ushort>();
      foreach (ushort x in now) if (!prev.Contains(x)) Out(String.Format("{0,-8} DOWN {1}", col, col == "MEDIA" ? "usage=0x" + x.ToString("X3") : "button " + x));
      foreach (ushort x in prev) if (!now.Contains(x)) Out(String.Format("{0,-8} UP   {1}", col, col == "MEDIA" ? "usage=0x" + x.ToString("X3") : "button " + x));
      prevBtn[key] = now;
      uint v;
      if (col == "GAMEPAD" && HidP_GetUsageValue(0, 1, 0, 0x39, out v, pp, rep, (uint)sz) == OK) {
        uint pv; if (!prevHat.TryGetValue(key, out pv)) pv = 0;
        if (v != pv) Out("GAMEPAD  HAT  " + v + "  (1=up ... 8=up-left, other=released)");
        prevHat[key] = v;
      }
    } else {
      string hex = BitConverter.ToString(b).Replace("-", " "), ph;
      if (!prevRaw.TryGetValue(key, out ph) || ph != hex) { Out(col + " RAW id=0x" + b[0].ToString("X2") + ": " + hex); prevRaw[key] = hex; }
    }
  }
}
"@
Add-Type -TypeDefinition $src -ReferencedAssemblies System.Windows.Forms
[CB1Mon]::Run($Log, $Seconds)

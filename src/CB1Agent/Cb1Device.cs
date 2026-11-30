using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using static CB1Agent.Native;

namespace CB1Agent;

/// <summary>
/// PXN-CB1 input via Raw Input (gamepad report 0x01) and LED control (vendor report 0x24).
/// Must be created on the UI thread, since it needs a message loop.
/// </summary>
internal sealed class Cb1Device : NativeWindow, IDisposable {
  /// <summary>Raised with the button number (1..26).</summary>
  public event Action<int> ButtonDown;
  public event Action<int> ButtonUp;
  /// <summary>Raised with the hat direction: 0 = centre, 1 = up, then clockwise to 8.</summary>
  public event Action<int> HatChanged;
  /// <summary>Raised on the first report from a device (connect or reconnect).</summary>
  public event Action DeviceSeen;

  private const string VidPid = "VID_36E6&PID_8001";
  private const int LedReportLength = 64;
  private const byte LedReportId = 0x24;
  private const byte GamepadReportId = 0x01;
  private const ushort ButtonUsagePage = 0x09;
  private const ushort GenericDesktopPage = 0x01;
  private const ushort HatSwitchUsage = 0x39;
  private const uint RimTypeHid = 2;

  // A lighting report captured from the device; used until the device sends its own.
  private const string CapturedLedReport =
      "24 20 00 FF 00 08 00 00 00 00 00 00 FF 00 00 FF FF 00 00 FF 00 00 FF FF 00 00 FF " +
      "00 00 00 FF 00 FF 00 FF FF FF 00 02 00 08 08 0A";

  private readonly Dictionary<IntPtr, string> _names = new();
  private readonly Dictionary<IntPtr, IntPtr> _preparsed = new();
  private readonly HashSet<IntPtr> _seen = new();
  // The last 0x24 report received; LED writes reuse it and only replace the RGB bytes.
  private readonly byte[] _ledTemplate = DefaultLedTemplate();

  private HashSet<ushort> _previousButtons = new();
  private uint _previousHat;
  private string _ledPath;
  private SafeFileHandle _ledHandle;

  public void Start() {
    CreateHandle(new CreateParams());
    var devices = new RawInputDevice[] {
      new() { UsagePage = 1, Usage = 4, Flags = RidevInputSink, Target = Handle },  // Joystick.
      new() { UsagePage = 1, Usage = 5, Flags = RidevInputSink, Target = Handle },  // Gamepad.
    };
    if (!RegisterRawInputDevices(devices, (uint)devices.Length,
            (uint)Marshal.SizeOf<RawInputDevice>())) {
      Log.Write("ERROR RegisterRawInputDevices " + Marshal.GetLastWin32Error());
    }
  }

  /// <summary>Sets the LED color. Returns false if the device is absent or the write fails.
  /// </summary>
  public bool SetColor(Color color) {
    if (_ledPath == null) {
      return false;
    }
    var report = (byte[])_ledTemplate.Clone();
    report[0] = LedReportId;
    report[2] = color.R;
    report[3] = color.G;
    report[4] = color.B;
    // One retry: the handle goes stale when the device is unplugged and plugged back in.
    for (int attempt = 0; attempt < 2; attempt++) {
      try {
        if (_ledHandle == null || _ledHandle.IsInvalid) {
          _ledHandle = CreateFile(_ledPath, GenericReadWrite, FileShareReadWrite, IntPtr.Zero,
              OpenExisting, 0, IntPtr.Zero);
          if (_ledHandle.IsInvalid) {
            Log.Write("LED: cannot open device " + Marshal.GetLastWin32Error());
            ResetLedHandle();
            return false;
          }
        }
        if (WriteFile(_ledHandle, report, LedReportLength, out _, IntPtr.Zero)) {
          return true;
        }
        Log.Write("LED: WriteFile failed " + Marshal.GetLastWin32Error());
      } catch (Exception e) {
        Log.Write("LED EXC " + e.Message);
      }
      ResetLedHandle();
    }
    return false;
  }

  public void Dispose() {
    ResetLedHandle();
    foreach (IntPtr p in _preparsed.Values) {
      Marshal.FreeHGlobal(p);
    }
    _preparsed.Clear();
    DestroyHandle();
  }

  protected override void WndProc(ref Message m) {
    if (m.Msg == WmInput) {
      try {
        OnInput(m.LParam);
      } catch (Exception e) {
        Log.Write("Input EXC " + e);
      }
    }
    base.WndProc(ref m);
  }

  private static byte[] DefaultLedTemplate() {
    var report = new byte[LedReportLength];
    Convert.FromHexString(CapturedLedReport.Replace(" ", "")).CopyTo(report, 0);
    return report;
  }

  private string DeviceName(IntPtr device) {
    if (_names.TryGetValue(device, out string name)) {
      return name;
    }
    uint size = 0;
    GetRawInputDeviceInfo(device, RidiDeviceName, IntPtr.Zero, ref size);
    IntPtr buffer = Marshal.AllocHGlobal((int)size * 2 + 2);
    try {
      GetRawInputDeviceInfo(device, RidiDeviceName, buffer, ref size);
      name = Marshal.PtrToStringUni(buffer) ?? "";
    } finally {
      Marshal.FreeHGlobal(buffer);
    }
    return _names[device] = name;
  }

  private IntPtr PreparsedData(IntPtr device) {
    if (_preparsed.TryGetValue(device, out IntPtr data)) {
      return data;
    }
    uint size = 0;
    GetRawInputDeviceInfo(device, RidiPreparsedData, IntPtr.Zero, ref size);
    data = Marshal.AllocHGlobal((int)size);
    GetRawInputDeviceInfo(device, RidiPreparsedData, data, ref size);
    return _preparsed[device] = data;
  }

  private void OnInput(IntPtr rawInput) {
    uint headerSize = (uint)Marshal.SizeOf<RawInputHeader>();
    uint size = 0;
    GetRawInputData(rawInput, RidInput, IntPtr.Zero, ref size, headerSize);
    IntPtr buffer = Marshal.AllocHGlobal((int)size);
    try {
      if (GetRawInputData(rawInput, RidInput, buffer, ref size, headerSize) != size) {
        return;
      }
      var header = Marshal.PtrToStructure<RawInputHeader>(buffer);
      if (header.Type != RimTypeHid) {
        return;
      }
      string name = DeviceName(header.Device);
      if (name.IndexOf(VidPid, StringComparison.OrdinalIgnoreCase) < 0) {
        return;
      }

      // RAWHID: dwSizeHid, dwCount, then dwCount reports of dwSizeHid bytes each.
      IntPtr body = buffer + (int)headerSize;
      int reportSize = Marshal.ReadInt32(body, 0);
      int reportCount = Marshal.ReadInt32(body, 4);
      IntPtr preparsed = PreparsedData(header.Device);
      bool first = _seen.Add(header.Device);
      if (first) {
        _ledPath = name;
        ResetLedHandle();
        Log.Write("CB1 detected: " + name);
      }
      for (int i = 0; i < reportCount; i++) {
        OnReport(body + 8 + i * reportSize, reportSize, preparsed);
      }
      if (first) {
        DeviceSeen?.Invoke();
      }
    } finally {
      Marshal.FreeHGlobal(buffer);
    }
  }

  private void OnReport(IntPtr report, int size, IntPtr preparsed) {
    byte id = Marshal.ReadByte(report);
    if (id == LedReportId) {
      Marshal.Copy(report, _ledTemplate, 0, Math.Min(size, LedReportLength));
      return;
    }
    if (id != GamepadReportId) {
      return;
    }

    var usages = new ushort[64];
    uint count = (uint)usages.Length;
    if (HidP_GetUsages(HidPInput, ButtonUsagePage, 0, usages, ref count, preparsed, report,
            (uint)size) != HidPStatusSuccess) {
      return;
    }
    var pressed = new HashSet<ushort>();
    for (int i = 0; i < count; i++) {
      pressed.Add(usages[i]);
    }
    foreach (ushort button in _previousButtons) {
      if (!pressed.Contains(button)) {
        ButtonUp?.Invoke(button);
      }
    }
    foreach (ushort button in pressed) {
      if (!_previousButtons.Contains(button)) {
        ButtonDown?.Invoke(button);
      }
    }
    _previousButtons = pressed;

    if (HidP_GetUsageValue(HidPInput, GenericDesktopPage, 0, HatSwitchUsage, out uint hat,
            preparsed, report, (uint)size) == HidPStatusSuccess) {
      if (hat > 8) {
        hat = 0;
      }
      if (hat != _previousHat) {
        _previousHat = hat;
        HatChanged?.Invoke((int)hat);
      }
    }
  }

  private void ResetLedHandle() {
    _ledHandle?.Dispose();
    _ledHandle = null;
  }
}

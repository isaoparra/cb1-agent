using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CB1Agent;

/// <summary>Win32 P/Invoke declarations and small helpers built on them.</summary>
internal static class Native {
  // ------------------------------------------------------ Raw Input / HID

  [StructLayout(LayoutKind.Sequential)]
  public struct RawInputDevice {
    public ushort UsagePage;
    public ushort Usage;
    public uint Flags;
    public IntPtr Target;
  }

  [StructLayout(LayoutKind.Sequential)]
  public struct RawInputHeader {
    public uint Type;
    public uint Size;
    public IntPtr Device;
    public IntPtr WParam;
  }

  public const int WmInput = 0x00FF;
  public const uint RidInput = 0x10000003;
  public const uint RidiDeviceName = 0x20000007;
  public const uint RidiPreparsedData = 0x20000005;
  public const uint RidevInputSink = 0x100;
  public const int HidPInput = 0;
  public const int HidPStatusSuccess = 0x00110000;

  public const uint GenericReadWrite = 0xC0000000;
  public const uint FileShareReadWrite = 3;
  public const uint OpenExisting = 3;

  [DllImport("user32.dll", SetLastError = true)]
  public static extern bool RegisterRawInputDevices(
      RawInputDevice[] devices, uint count, uint size);

  [DllImport("user32.dll")]
  public static extern uint GetRawInputData(
      IntPtr rawInput, uint command, IntPtr data, ref uint size, uint headerSize);

  [DllImport("user32.dll", CharSet = CharSet.Unicode)]
  public static extern uint GetRawInputDeviceInfo(
      IntPtr device, uint command, IntPtr data, ref uint size);

  [DllImport("hid.dll")]
  public static extern int HidP_GetUsages(
      int reportType, ushort usagePage, ushort linkCollection, [Out] ushort[] usages,
      ref uint usageLength, IntPtr preparsedData, IntPtr report, uint reportLength);

  [DllImport("hid.dll")]
  public static extern int HidP_GetUsageValue(
      int reportType, ushort usagePage, ushort linkCollection, ushort usage, out uint value,
      IntPtr preparsedData, IntPtr report, uint reportLength);

  [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
  public static extern SafeFileHandle CreateFile(
      string name, uint access, uint share, IntPtr security, uint disposition, uint flags,
      IntPtr template);

  [DllImport("kernel32.dll", SetLastError = true)]
  public static extern bool WriteFile(
      SafeFileHandle file, byte[] buffer, int length, out int written, IntPtr overlapped);

  // -------------------------------------------------------------- Windows

  public delegate bool EnumWindowsProc(IntPtr window, IntPtr param);

  public const uint GwOwner = 4;
  public const uint GaRootOwner = 3;
  public const int GwlExStyle = -20;
  public const int WsExToolWindow = 0x80;
  public const int WsExNoActivate = 0x08000000;
  public const int SwMinimize = 6;
  public const int SwRestore = 9;
  public const int DwmwaCloaked = 14;
  public const uint KeyEventExtendedKey = 1;
  public const uint KeyEventKeyUp = 2;
  public const byte VkAlt = 0x12;
  public const byte VkLWin = 0x5B;
  public const byte VkRWin = 0x5C;
  public const byte VkD = 0x44;

  [DllImport("user32.dll")]
  public static extern bool EnumWindows(EnumWindowsProc callback, IntPtr param);

  [DllImport("user32.dll")]
  public static extern bool IsWindowVisible(IntPtr window);

  [DllImport("user32.dll")]
  public static extern bool IsWindow(IntPtr window);

  [DllImport("user32.dll")]
  public static extern bool IsIconic(IntPtr window);

  [DllImport("user32.dll")]
  public static extern IntPtr GetWindow(IntPtr window, uint command);

  [DllImport("user32.dll")]
  public static extern IntPtr GetAncestor(IntPtr window, uint flags);

  [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
  public static extern int GetWindowLong(IntPtr window, int index);

  [DllImport("user32.dll", CharSet = CharSet.Unicode)]
  public static extern int GetWindowText(IntPtr window, StringBuilder text, int maxCount);

  [DllImport("user32.dll", CharSet = CharSet.Unicode)]
  public static extern int GetClassName(IntPtr window, StringBuilder name, int maxCount);

  [DllImport("user32.dll")]
  public static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

  [DllImport("user32.dll")]
  public static extern IntPtr GetForegroundWindow();

  [DllImport("user32.dll")]
  public static extern bool SetForegroundWindow(IntPtr window);

  [DllImport("user32.dll")]
  public static extern bool BringWindowToTop(IntPtr window);

  [DllImport("user32.dll")]
  public static extern bool ShowWindow(IntPtr window, int command);

  [DllImport("user32.dll")]
  public static extern bool AttachThreadInput(uint attach, uint attachTo, bool doAttach);

  [DllImport("kernel32.dll")]
  public static extern uint GetCurrentThreadId();

  [DllImport("user32.dll")]
  public static extern bool LockWorkStation();

  [DllImport("user32.dll", EntryPoint = "keybd_event")]
  public static extern void KeybdEvent(byte vk, byte scan, uint flags, UIntPtr extraInfo);

  [DllImport("dwmapi.dll")]
  public static extern int DwmGetWindowAttribute(
      IntPtr window, int attribute, out int value, int size);

  // ---------------------------------------------------- Processes / shell

  public const uint ProcessQueryLimitedInformation = 0x1000;
  public const int QunsRunningD3DFullScreen = 3;

  [DllImport("kernel32.dll", SetLastError = true)]
  public static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

  [DllImport("kernel32.dll")]
  public static extern bool CloseHandle(IntPtr handle);

  [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
  public static extern bool QueryFullProcessImageName(
      IntPtr process, uint flags, StringBuilder path, ref uint size);

  [DllImport("shell32.dll")]
  public static extern int SHQueryUserNotificationState(out int state);

  // -------------------------------------------------------------- Helpers

  /// <summary>Full executable path of a process, or null if it cannot be queried.</summary>
  public static string ProcessPath(uint processId) {
    IntPtr process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
    if (process == IntPtr.Zero) {
      return null;
    }
    try {
      var path = new StringBuilder(1024);
      uint size = (uint)path.Capacity;
      return QueryFullProcessImageName(process, 0, path, ref size) ? path.ToString() : null;
    } finally {
      CloseHandle(process);
    }
  }

  public static string WindowText(IntPtr window) {
    var text = new StringBuilder(512);
    GetWindowText(window, text, text.Capacity);
    return text.ToString();
  }

  public static string ClassName(IntPtr window) {
    var name = new StringBuilder(256);
    GetClassName(window, name, name.Capacity);
    return name.ToString();
  }

  public static string WindowExe(IntPtr window) {
    GetWindowThreadProcessId(window, out uint processId);
    return ProcessPath(processId);
  }

  /// <summary>Presses the keys in order, then releases them in reverse order.</summary>
  public static void SendKeyCombo(params byte[] keys) {
    foreach (byte vk in keys) {
      KeybdEvent(vk, 0, ExtendedFlag(vk), UIntPtr.Zero);
    }
    for (int i = keys.Length - 1; i >= 0; i--) {
      KeybdEvent(keys[i], 0, KeyEventKeyUp | ExtendedFlag(keys[i]), UIntPtr.Zero);
    }
  }

  private static uint ExtendedFlag(byte vk) {
    return vk is VkLWin or VkRWin ? KeyEventExtendedKey : 0;
  }
}

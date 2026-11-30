using static CB1Agent.Native;

namespace CB1Agent;

/// <summary>Enumerating, describing and activating top-level windows.</summary>
internal static class WindowUtil {
  private const int MaxTitleLength = 60;

  private static readonly HashSet<string> IgnoredClasses = new(StringComparer.OrdinalIgnoreCase) {
    "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow",
  };

  /// <summary>Alt+Tab-style windows in Z order, topmost first.</summary>
  /// <param name="currentDesktopOnly">
  /// True to return only windows on the current virtual desktop (not cloaked).
  /// </param>
  public static List<IntPtr> TopLevelWindows(bool currentDesktopOnly) {
    var list = new List<IntPtr>();
    uint ownProcessId = (uint)Environment.ProcessId;
    EnumWindows((window, _) => {
      if (IsAltTabWindow(window, ownProcessId, currentDesktopOnly)) {
        list.Add(window);
      }
      return true;
    }, IntPtr.Zero);
    return list;
  }

  /// <summary>Brings a window to the front, switching virtual desktop if needed.</summary>
  public static bool Activate(IntPtr window) {
    if (!IsWindow(window)) {
      return false;
    }
    try {
      VirtualDesktops.SwitchToWindow(window);
    } catch (Exception e) {
      Log.Write("SwitchToWindow: " + e.Message);
    }
    if (IsIconic(window)) {
      ShowWindow(window, SwRestore);
    }

    // Windows only lets the foreground thread change the foreground window, so borrow its input.
    uint foregroundThread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
    uint ownThread = GetCurrentThreadId();
    bool attached = foregroundThread != 0 && foregroundThread != ownThread &&
        AttachThreadInput(ownThread, foregroundThread, true);
    try {
      BringWindowToTop(window);
      SetForegroundWindow(window);
    } finally {
      if (attached) {
        AttachThreadInput(ownThread, foregroundThread, false);
      }
    }

    if (GetForegroundWindow() != window) {
      // Fallback: a synthetic key event of our own unlocks SetForegroundWindow.
      KeybdEvent(VkAlt, 0, 0, UIntPtr.Zero);
      KeybdEvent(VkAlt, 0, KeyEventKeyUp, UIntPtr.Zero);
      SetForegroundWindow(window);
    }
    return GetForegroundWindow() == window;
  }

  /// <summary>The root owner of the foreground window.</summary>
  public static IntPtr ForegroundRoot() {
    IntPtr window = GetForegroundWindow();
    IntPtr root = GetAncestor(window, GaRootOwner);
    return root != IntPtr.Zero ? root : window;
  }

  /// <summary>The window title, shortened for display.</summary>
  public static string Describe(IntPtr window) {
    string title = WindowText(window);
    return title.Length > MaxTitleLength ? title[..(MaxTitleLength - 3)] + "..." : title;
  }

  private static bool IsAltTabWindow(IntPtr window, uint ownProcessId, bool currentDesktopOnly) {
    if (!IsWindowVisible(window) || GetWindow(window, GwOwner) != IntPtr.Zero) {
      return false;
    }
    int exStyle = GetWindowLong(window, GwlExStyle);
    if ((exStyle & (WsExToolWindow | WsExNoActivate)) != 0) {
      return false;
    }
    if (WindowText(window).Length == 0 || IgnoredClasses.Contains(ClassName(window))) {
      return false;
    }
    GetWindowThreadProcessId(window, out uint processId);
    if (processId == ownProcessId) {
      return false;
    }
    // Windows on other virtual desktops are "cloaked" by DWM.
    bool cloaked = DwmGetWindowAttribute(window, DwmwaCloaked, out int value, sizeof(int)) == 0 &&
        value != 0;
    return !(currentDesktopOnly && cloaked);
  }
}

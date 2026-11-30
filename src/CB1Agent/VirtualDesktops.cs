using System.Runtime.InteropServices;

namespace CB1Agent;

/// <summary>
/// Windows 10 virtual desktops through the shell's internal COM interfaces.
/// The interface GUIDs change between Windows releases; these match Windows 10 2004–22H2
/// (builds 19041–19045).
/// </summary>
internal static class VirtualDesktops {
  private static readonly Guid ClsidImmersiveShell = new("C2F03A33-21F5-47FA-B4BB-156362A2F239");
  private static readonly Guid ClsidVdmInternal = new("C5E0CDCA-7B6E-41B2-9FC4-D93975CC467B");
  private static readonly Guid ClsidVdm = new("AA509086-5CA9-4C25-8F95-589D3C07B48A");
  private static readonly Guid ClsidPinnedApps = new("B5A399E7-1C87-46B8-88E9-FC5747B171BD");

  private static IVirtualDesktopManagerInternal _manager;
  private static IVirtualDesktopManager _publicManager;
  private static IApplicationViewCollection _views;
  private static IVirtualDesktopPinnedApps _pinnedApps;

  /// <summary>Zero-based index of the current desktop.</summary>
  public static int CurrentIndex() {
    return Run(() => IndexOf(All(), _manager.GetCurrentDesktop().GetId()));
  }

  public static int Count() {
    return Run(() => _manager.GetCount());
  }

  /// <summary>Switches to a desktop (zero-based), optionally creating missing ones.</summary>
  public static void GoTo(int index, bool createMissing) {
    Run(() => {
      List<IVirtualDesktop> all = EnsureDesktops(index, createMissing);
      if (index < all.Count) {
        _manager.SwitchDesktop(all[index]);
      }
      return 0;
    });
  }

  /// <summary>Switches to the next (+1) or previous (-1) desktop, wrapping around.</summary>
  public static void Step(int direction) {
    Run(() => {
      List<IVirtualDesktop> all = All();
      _manager.SwitchDesktop(all[Neighbour(all, direction)]);
      return 0;
    });
  }

  /// <summary>If the window lives on another desktop, switches to that desktop.</summary>
  public static void SwitchToWindow(IntPtr window) {
    Run(() => {
      if (_publicManager.IsWindowOnCurrentVirtualDesktop(window)) {
        return 0;
      }
      Guid id = _publicManager.GetWindowDesktopId(window);
      if (id != Guid.Empty) {
        _manager.SwitchDesktop(_manager.FindDesktop(ref id));
      }
      return 0;
    });
  }

  /// <summary>Moves a window to a desktop (zero-based), optionally creating missing ones.</summary>
  public static void MoveWindowTo(IntPtr window, int index, bool createMissing) {
    Run(() => {
      List<IVirtualDesktop> all = EnsureDesktops(index, createMissing);
      if (index < all.Count) {
        WithView(window, view => {
          _manager.MoveViewToDesktop(view, all[index]);
          return 0;
        });
      }
      return 0;
    });
  }

  /// <summary>Moves a window to the adjacent desktop. Returns the zero-based target.</summary>
  public static int MoveWindowStep(IntPtr window, int direction) {
    return Run(() => {
      List<IVirtualDesktop> all = All();
      int target = Neighbour(all, direction);
      return WithView(window, view => {
        _manager.MoveViewToDesktop(view, all[target]);
        return target;
      });
    });
  }

  /// <summary>Whether the window is shown on all desktops.</summary>
  public static bool IsPinned(IntPtr window) {
    return Run(() => WithView(window, view => _pinnedApps.IsViewPinned(view)));
  }

  /// <summary>Toggles "show on all desktops". Returns true if the window is now pinned.</summary>
  public static bool TogglePinned(IntPtr window) {
    return Run(() => WithView(window, view => {
      bool pinned = _pinnedApps.IsViewPinned(view);
      if (pinned) {
        _pinnedApps.UnpinView(view);
      } else {
        _pinnedApps.PinView(view);
      }
      return !pinned;
    }));
  }

  private static void Init() {
    if (_manager != null) {
      return;
    }
    var shell = (IServiceProvider10)Activator.CreateInstance(
        Type.GetTypeFromCLSID(ClsidImmersiveShell));
    _manager = QueryService<IVirtualDesktopManagerInternal>(shell, ClsidVdmInternal);
    _views = QueryService<IApplicationViewCollection>(
        shell, typeof(IApplicationViewCollection).GUID);
    _pinnedApps = QueryService<IVirtualDesktopPinnedApps>(shell, ClsidPinnedApps);
    _publicManager = (IVirtualDesktopManager)Activator.CreateInstance(
        Type.GetTypeFromCLSID(ClsidVdm));
  }

  private static T QueryService<T>(IServiceProvider10 shell, Guid service) {
    Guid iid = typeof(T).GUID;
    return (T)shell.QueryService(ref service, ref iid);
  }

  /// <summary>
  /// Runs <paramref name="action"/>, retrying once with fresh COM objects: they die when
  /// explorer.exe restarts.
  /// </summary>
  private static T Run<T>(Func<T> action) {
    try {
      Init();
      return action();
    } catch (Exception e) when (e is COMException or InvalidCastException) {
      _manager = null;
      Init();
      return action();
    }
  }

  /// <summary>Calls <paramref name="action"/> with the window's view, then releases it.</summary>
  private static T WithView<T>(IntPtr window, Func<IntPtr, T> action) {
    int hresult = _views.GetViewForHwnd(window, out IntPtr view);
    if (hresult != 0 || view == IntPtr.Zero) {
      throw new InvalidOperationException("This window does not support virtual desktops");
    }
    try {
      return action(view);
    } finally {
      Marshal.Release(view);
    }
  }

  private static List<IVirtualDesktop> All() {
    IObjectArray array = _manager.GetDesktops();
    int count = array.GetCount();
    Guid iid = typeof(IVirtualDesktop).GUID;
    var list = new List<IVirtualDesktop>(count);
    for (int i = 0; i < count; i++) {
      array.GetAt(i, ref iid, out object desktop);
      list.Add((IVirtualDesktop)desktop);
    }
    return list;
  }

  private static List<IVirtualDesktop> EnsureDesktops(int index, bool createMissing) {
    List<IVirtualDesktop> all = All();
    while (createMissing && all.Count <= index) {
      _manager.CreateDesktopW();
      all = All();
    }
    return all;
  }

  private static int Neighbour(List<IVirtualDesktop> all, int direction) {
    int current = IndexOf(all, _manager.GetCurrentDesktop().GetId());
    return ((current + direction) % all.Count + all.Count) % all.Count;
  }

  private static int IndexOf(List<IVirtualDesktop> all, Guid id) {
    return all.FindIndex(d => d.GetId() == id);
  }

  // ------------------------------------------------------------------ COM
  // Methods are declared in vtable order; unused ones only reserve their slot.

  [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IServiceProvider10 {
    [return: MarshalAs(UnmanagedType.IUnknown)]
    object QueryService(ref Guid service, ref Guid riid);
  }

  [ComImport, Guid("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IObjectArray {
    int GetCount();
    void GetAt(int index, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object obj);
  }

  [ComImport, Guid("FF72FFDD-BE7E-43FC-9C03-AD81681E88E4")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IVirtualDesktop {
    [return: MarshalAs(UnmanagedType.Bool)]
    bool IsViewVisible(IntPtr view);
    Guid GetId();
  }

  [ComImport, Guid("F31574D6-B682-4CDC-BD56-1827860ABEC6")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IVirtualDesktopManagerInternal {
    int GetCount();
    void MoveViewToDesktop(IntPtr view, IVirtualDesktop desktop);
    [return: MarshalAs(UnmanagedType.Bool)]
    bool CanViewMoveDesktops(IntPtr view);
    IVirtualDesktop GetCurrentDesktop();
    IObjectArray GetDesktops();
    [PreserveSig]
    int GetAdjacentDesktop(IVirtualDesktop from, int direction, out IVirtualDesktop desktop);
    void SwitchDesktop(IVirtualDesktop desktop);
    IVirtualDesktop CreateDesktopW();
    void RemoveDesktop(IVirtualDesktop desktop, IVirtualDesktop fallback);
    IVirtualDesktop FindDesktop(ref Guid id);
  }

  [ComImport, Guid("1841C6D7-4F9D-42C0-AF41-8747538F10E5")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IApplicationViewCollection {
    [PreserveSig] int GetViews(out IntPtr array);
    [PreserveSig] int GetViewsByZOrder(out IntPtr array);
    [PreserveSig] int GetViewsByAppUserModelId(IntPtr id, out IntPtr array);
    [PreserveSig] int GetViewForHwnd(IntPtr window, out IntPtr view);
  }

  [ComImport, Guid("4CE81583-1E4C-4632-A621-07A53543148F")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IVirtualDesktopPinnedApps {
    [return: MarshalAs(UnmanagedType.Bool)]
    bool IsAppIdPinned([MarshalAs(UnmanagedType.LPWStr)] string appId);
    void PinAppID([MarshalAs(UnmanagedType.LPWStr)] string appId);
    void UnpinAppID([MarshalAs(UnmanagedType.LPWStr)] string appId);
    [return: MarshalAs(UnmanagedType.Bool)]
    bool IsViewPinned(IntPtr view);
    void PinView(IntPtr view);
    void UnpinView(IntPtr view);
  }

  [ComImport, Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B")]
  [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IVirtualDesktopManager {
    [return: MarshalAs(UnmanagedType.Bool)]
    bool IsWindowOnCurrentVirtualDesktop(IntPtr window);
    Guid GetWindowDesktopId(IntPtr window);
    void MoveWindowToDesktop(IntPtr window, ref Guid id);
  }
}

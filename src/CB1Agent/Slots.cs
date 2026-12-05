using System.Diagnostics;
using System.Text.Json;
using static CB1Agent.Native;

namespace CB1Agent;

/// <summary>
/// Program slots: holding a slot button pins the active window to it, tapping it brings that
/// window back. Slots persist in %APPDATA%\CB1Agent\slots.json.
/// </summary>
internal sealed class Slots {
  public enum GoResult { Empty, Activated, Launched, NotFound }

  public sealed class Slot {
    public string Exe { get; set; }
    public string WindowClass { get; set; }
    public string Title { get; set; }
    public long Hwnd { get; set; }
  }

  private static readonly string FilePath = Path.Combine(Log.Dir, "slots.json");
  private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

  private readonly Dictionary<int, Slot> _slots;

  public Slots() {
    try {
      _slots = File.Exists(FilePath)
          ? JsonSerializer.Deserialize<Dictionary<int, Slot>>(File.ReadAllText(FilePath)) ?? new()
          : new();
    } catch (Exception e) {
      Log.Write("Invalid slots.json: " + e.Message);
      _slots = new();
    }
  }

  /// <summary>Pins the active window to a slot. Returns its title, or null.</summary>
  public string Pin(int slot) {
    IntPtr window = WindowUtil.ForegroundRoot();
    string exe = WindowExe(window);
    if (window == IntPtr.Zero || exe == null || WindowText(window).Length == 0 ||
        !WindowUtil.TopLevelWindows(currentDesktopOnly: false).Contains(window)) {
      return null;
    }
    _slots[slot] = new Slot {
      Exe = exe,
      WindowClass = ClassName(window),
      Title = WindowText(window),
      Hwnd = window.ToInt64(),
    };
    Save();
    Log.Write($"Slot {slot} = {exe} | {WindowText(window)}");
    return WindowUtil.Describe(window);
  }

  /// <summary>
  /// Activates the slot's window. If it was closed, looks for another window of the same program
  /// and, failing that, optionally launches the program.
  /// </summary>
  public GoResult Go(int slot, bool launchIfMissing, out string name) {
    name = null;
    if (!_slots.TryGetValue(slot, out Slot s)) {
      return GoResult.Empty;
    }
    name = Path.GetFileNameWithoutExtension(s.Exe);

    IntPtr window = Window(slot);
    if (window != IntPtr.Zero) {
      name = WindowUtil.Describe(window);
      WindowUtil.Activate(window);
      return GoResult.Activated;
    }
    if (launchIfMissing && File.Exists(s.Exe)) {
      Process.Start(new ProcessStartInfo(s.Exe) {
        UseShellExecute = true,
        WorkingDirectory = Path.GetDirectoryName(s.Exe),
      });
      return GoResult.Launched;
    }
    return GoResult.NotFound;
  }

  /// <summary>
  /// The slot's window without activating it: the pinned window if it is still open, otherwise
  /// another window of the same program. Zero if the slot is empty or the program is not running.
  /// </summary>
  public IntPtr Window(int slot) {
    if (!_slots.TryGetValue(slot, out Slot s)) {
      return IntPtr.Zero;
    }
    IntPtr window = new(s.Hwnd);
    bool sameWindow = IsWindow(window) &&
        string.Equals(WindowExe(window), s.Exe, StringComparison.OrdinalIgnoreCase);
    if (!sameWindow) {
      window = FindReplacement(s);
      if (window != IntPtr.Zero) {
        s.Hwnd = window.ToInt64();
        Save();
      }
    }
    return window;
  }

  /// <summary>
  /// Finds another window of the same program, preferring same class and title, then same
  /// class, then any window of that executable.
  /// </summary>
  private static IntPtr FindReplacement(Slot s) {
    List<IntPtr> candidates = WindowUtil.TopLevelWindows(currentDesktopOnly: false)
        .Where(w => string.Equals(WindowExe(w), s.Exe, StringComparison.OrdinalIgnoreCase))
        .ToList();
    IntPtr match = candidates.FirstOrDefault(
        w => ClassName(w) == s.WindowClass && WindowText(w) == s.Title);
    if (match == IntPtr.Zero) {
      match = candidates.FirstOrDefault(w => ClassName(w) == s.WindowClass);
    }
    return match != IntPtr.Zero ? match : candidates.FirstOrDefault();
  }

  private void Save() {
    Directory.CreateDirectory(Log.Dir);
    File.WriteAllText(FilePath, JsonSerializer.Serialize(_slots, JsonOptions));
  }
}

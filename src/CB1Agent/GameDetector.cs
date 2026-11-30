using System.Diagnostics;

namespace CB1Agent;

/// <summary>
/// Detects a running game: a process under a known launcher folder, an executable from the
/// user's list, or any exclusive (D3D) full-screen application.
/// </summary>
internal sealed class GameDetector {
  private readonly Dictionary<int, string> _pathCache = new();

  /// <summary>Name of the detected game, or null if none is running.</summary>
  public string Check(Config config) {
    string found = null;
    var alive = new HashSet<int>();
    foreach (Process process in Process.GetProcesses()) {
      int id = process.Id;
      process.Dispose();
      alive.Add(id);
      if (!_pathCache.TryGetValue(id, out string path)) {
        _pathCache[id] = path = Native.ProcessPath((uint)id) ?? "";
      }
      if (found == null && path.Length > 0 && IsGame(path, config)) {
        found = Path.GetFileNameWithoutExtension(path);
      }
    }
    foreach (int id in _pathCache.Keys.Where(k => !alive.Contains(k)).ToList()) {
      _pathCache.Remove(id);
    }

    if (found == null && Native.SHQueryUserNotificationState(out int state) == 0 &&
        state == Native.QunsRunningD3DFullScreen) {
      found = "full screen";
    }
    return found;
  }

  private static bool IsGame(string path, Config config) {
    if (config.GameExcludes.Any(x => path.Contains(x, StringComparison.OrdinalIgnoreCase))) {
      return false;
    }
    string file = Path.GetFileName(path);
    if (config.GameExes.Any(x => string.Equals(x, file, StringComparison.OrdinalIgnoreCase))) {
      return true;
    }
    return config.GameFolders.Any(x => path.Contains(x, StringComparison.OrdinalIgnoreCase));
  }
}

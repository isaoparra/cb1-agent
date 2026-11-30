namespace CB1Agent;

/// <summary>Append-only log in %APPDATA%\CB1Agent\agent.log, rotated at about 2 MB.</summary>
internal static class Log {
  public static readonly string Dir = Path.Combine(
      Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CB1Agent");

  private const long MaxBytes = 2_000_000;
  private static readonly string FilePath = Path.Combine(Dir, "agent.log");
  private static readonly object Gate = new();

  public static void Write(string message) {
    try {
      lock (Gate) {
        Directory.CreateDirectory(Dir);
        var file = new FileInfo(FilePath);
        if (file.Exists && file.Length > MaxBytes) {
          File.Move(FilePath, FilePath + ".old", overwrite: true);
        }
        File.AppendAllText(FilePath,
            $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {message}{Environment.NewLine}");
      }
    } catch (Exception) {
      // Logging must never bring the agent down.
    }
  }
}

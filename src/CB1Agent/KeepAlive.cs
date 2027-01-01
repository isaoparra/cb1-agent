using System.Runtime.InteropServices;

namespace CB1Agent;

/// <summary>
/// Plays a short inaudible tone every few minutes on the outputs chosen in the tray menu, so
/// speakers that switch themselves off after a silence stay on. It works whether or not the
/// output is the default one, and keeps working while the agent is disabled or paused by a game.
/// </summary>
internal sealed class KeepAlive : IDisposable {
  // 20 Hz is at the edge of hearing, and at this level it is far below what the ear can detect.
  private const double ToneHz = 20;
  private static readonly TimeSpan ToneLength = TimeSpan.FromSeconds(5);

  private readonly System.Threading.Timer _timer;
  private volatile Config _config;

  public KeepAliveOutputs Outputs { get; } = new();

  private int _playing;
  private string _lastStatus;

  public KeepAlive(Config config) {
    _timer = new System.Threading.Timer(_ => Tick());
    Apply(config);
  }

  /// <summary>Uses a new configuration and plays the first tone right away.</summary>
  public void Apply(Config config) {
    _config = config;
    bool on = Outputs.Any && config.KeepAliveMinutes > 0;
    _timer.Change(on ? TimeSpan.Zero : Timeout.InfiniteTimeSpan,
        on ? TimeSpan.FromMinutes(config.KeepAliveMinutes) : Timeout.InfiniteTimeSpan);
  }

  /// <summary>Adds or removes an output from the tray menu.</summary>
  public void SetChosen(Audio.Device output, bool chosen) {
    Outputs.SetChosen(output, chosen);
    Apply(_config);
  }

  private void Tick() {
    if (Interlocked.Exchange(ref _playing, 1) != 0) {
      return;
    }
    try {
      Config config = _config;
      bool away = config.KeepAliveIdleMinutes > 0 &&
          IdleTime() >= TimeSpan.FromMinutes(config.KeepAliveIdleMinutes);
      Report(away ? "stopped, nobody is using the PC" : Play(config));
    } catch (Exception e) {
      Report("failed: " + e.Message);
    } finally {
      Volatile.Write(ref _playing, 0);
    }
  }

  /// <summary>Plays the tone on every chosen active output. Returns what happened.</summary>
  internal string Play(Config config) {
    List<Audio.Device> outputs = Outputs.Active();
    if (outputs.Count == 0) {
      return "no chosen output connected";
    }
    var results = new List<string>();
    foreach (Audio.Device output in outputs) {
      try {
        Audio.PlayTone(output.Id, ToneHz, config.KeepAliveLevelDb, ToneLength);
        results.Add("playing on " + output.Name);
      } catch (Exception e) {
        results.Add($"{output.Name} failed: {e.Message}");
      }
    }
    return string.Join(" | ", results);
  }

  /// <summary>Logs only changes, so the log does not fill up with one line per tone.</summary>
  private void Report(string status) {
    if (status != _lastStatus) {
      _lastStatus = status;
      Log.Write("Keep-alive: " + status);
    }
  }

  /// <summary>Time since the last keyboard or mouse input.</summary>
  internal static TimeSpan IdleTime() {
    var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
    return GetLastInputInfo(ref info)
        ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.Time))
        : TimeSpan.Zero;
  }

  [DllImport("user32.dll")]
  private static extern bool GetLastInputInfo(ref LastInputInfo info);

  [StructLayout(LayoutKind.Sequential)]
  private struct LastInputInfo {
    public uint Size;
    public uint Time;
  }

  public void Dispose() {
    _timer.Dispose();
  }
}

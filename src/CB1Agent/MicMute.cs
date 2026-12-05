using System.Text.Json;
using System.Text.Json.Serialization;

namespace CB1Agent;

/// <summary>
/// Mutes the default microphones with the method chosen in the tray menu:
/// <list type="bullet">
/// <item>SystemMute sets the Windows mute flag. Apps see the microphone as muted, and some
/// (Google Meet) show a "muted by system" alert.</item>
/// <item>Volume saves the microphone level and sets it to 0%. Windows does not report it as
/// muted, so those alerts do not appear. Unmuting restores the saved level.</item>
/// </list>
/// The method and the saved levels persist in %APPDATA%\CB1Agent\mic.json, so a microphone
/// left at 0% can be restored after a restart. Unmuting or switching methods never leaves a
/// microphone at 0%.
/// </summary>
internal sealed class MicMute {
  public enum Method { SystemMute, Volume }

  private sealed class State {
    public Method Method { get; set; } = Method.SystemMute;
    /// <summary>Level (0..1) of each microphone before the Volume method set it to 0.</summary>
    public Dictionary<string, float> Levels { get; set; } = new();
  }

  /// <summary>Levels at or below this count as silent.</summary>
  private const float Silent = 0.005f;
  /// <summary>Saved levels below this are not restored; the fallback is used instead.</summary>
  private const float MinRestore = 0.05f;
  private const float FallbackLevel = 0.8f;

  private static readonly string FilePath = Path.Combine(Log.Dir, "mic.json");
  private static readonly JsonSerializerOptions JsonOptions = new() {
    WriteIndented = true,
    Converters = { new JsonStringEnumConverter() },
  };

  private readonly State _state;

  public MicMute() {
    try {
      _state = File.Exists(FilePath)
          ? JsonSerializer.Deserialize<State>(File.ReadAllText(FilePath), JsonOptions) ?? new()
          : new();
      _state.Levels ??= new();
    } catch (Exception e) {
      Log.Write("Invalid mic.json: " + e.Message);
      _state = new();
    }
    if (_state.Method == Method.SystemMute) {
      try {
        RepairVolume();
      } catch (Exception e) {
        Log.Write("Restoring microphone volume: " + e.Message);
      }
    }
  }

  public Method Current => _state.Method;

  public static string Describe(Method method) {
    return method == Method.SystemMute ? "system mute method" : "volume method";
  }

  /// <summary>Level (0..1) of the first default microphone, or null if there is none.</summary>
  public float? Level() {
    List<(string Id, Audio.Endpoint Endpoint)> mics = Microphones();
    return mics.Count > 0 ? mics[0].Endpoint.Level : null;
  }

  /// <summary>Mutes (true), unmutes (false) or toggles (null). Returns true if now muted.</summary>
  public bool Set(bool? mute) {
    bool? result = null;
    foreach ((string id, Audio.Endpoint endpoint) in Microphones()) {
      result ??= mute ?? !IsMuted(endpoint);
      Apply(id, endpoint, result.Value);
    }
    Save();
    return result ?? false;
  }

  /// <summary>
  /// Switches the method, keeping the microphones muted or unmuted as they were. Returns true
  /// if they are muted.
  /// </summary>
  public bool SetMethod(Method method) {
    List<(string Id, Audio.Endpoint Endpoint)> mics = Microphones();
    bool muted = mics.Count > 0 && IsMuted(mics[0].Endpoint);
    _state.Method = method;
    foreach ((string id, Audio.Endpoint endpoint) in mics) {
      Apply(id, endpoint, muted);
    }
    Save();
    Log.Write($"Microphone mute method: {method} (muted: {muted})");
    return muted;
  }

  private static List<(string Id, Audio.Endpoint Endpoint)> Microphones() {
    return Audio.DefaultMicIds()
        .Select(id => (id, Audio.OpenEndpoint(id)))
        .Where(m => m.Item2 != null)
        .ToList();
  }

  /// <summary>Muted by either method: the mute flag is set or the level is 0%.</summary>
  private static bool IsMuted(Audio.Endpoint endpoint) {
    return endpoint.Muted || endpoint.Level <= Silent;
  }

  private void Apply(string id, Audio.Endpoint endpoint, bool mute) {
    if (mute && _state.Method == Method.Volume) {
      float level = endpoint.Level;
      if (level > Silent) {
        _state.Levels[id] = level;
      }
      endpoint.Level = 0;
      endpoint.Muted = false;
    } else {
      RestoreLevel(id, endpoint);
      endpoint.Muted = mute;
    }
  }

  /// <summary>Brings a microphone at 0% back to its saved level (or the fallback).</summary>
  private void RestoreLevel(string id, Audio.Endpoint endpoint) {
    if (endpoint.Level > Silent) {
      return;
    }
    endpoint.Level = _state.Levels.TryGetValue(id, out float saved) && saved >= MinRestore
        ? saved
        : FallbackLevel;
  }

  /// <summary>
  /// With SystemMute, a microphone the Volume method left at 0% (for example, before the agent
  /// was restarted) gets its level back and is muted with the flag instead.
  /// </summary>
  private void RepairVolume() {
    foreach ((string id, Audio.Endpoint endpoint) in Microphones()) {
      if (_state.Levels.ContainsKey(id) && endpoint.Level <= Silent) {
        RestoreLevel(id, endpoint);
        endpoint.Muted = true;
        Log.Write("Microphone left at 0% by the volume method: level restored, muted by flag");
      }
    }
  }

  private void Save() {
    try {
      Directory.CreateDirectory(Log.Dir);
      File.WriteAllText(FilePath, JsonSerializer.Serialize(_state, JsonOptions));
    } catch (Exception e) {
      Log.Write("Saving mic.json: " + e.Message);
    }
  }
}

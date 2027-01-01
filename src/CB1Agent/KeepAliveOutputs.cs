using System.Text.Json;

namespace CB1Agent;

/// <summary>
/// Outputs chosen in the tray menu to receive the keep-alive tone, stored by device id in
/// %APPDATA%\CB1Agent\keepalive.json. Windows may give a device a new id when it is reconnected,
/// so a stored output whose id is not active is recognized by its name.
/// </summary>
internal sealed class KeepAliveOutputs {
  private sealed class State {
    public Dictionary<string, string> Outputs { get; set; } = new();
  }

  private static readonly string FilePath = Path.Combine(Log.Dir, "keepalive.json");
  private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

  // Replaced, never modified: the tone thread reads it while the menu changes it.
  private volatile Dictionary<string, string> _chosen = new();

  public KeepAliveOutputs() {
    try {
      if (File.Exists(FilePath)) {
        _chosen = JsonSerializer.Deserialize<State>(File.ReadAllText(FilePath))?.Outputs ?? new();
      }
    } catch (Exception e) {
      Log.Write("Invalid keepalive.json: " + e.Message);
    }
  }

  public bool Any => _chosen.Count > 0;

  /// <summary>The chosen outputs that are active now.</summary>
  public List<Audio.Device> Active() {
    List<Audio.Device> outputs = Audio.Outputs();
    Dictionary<string, string> chosen = _chosen;
    return outputs.Where(o => chosen.Any(c => Matches(c, o, outputs))).ToList();
  }

  public bool IsChosen(Audio.Device output) {
    return Active().Any(o => o.Id == output.Id);
  }

  public void SetChosen(Audio.Device output, bool chosen) {
    List<Audio.Device> outputs = Audio.Outputs();
    var updated = new Dictionary<string, string>(
        _chosen.Where(c => c.Key != output.Id && !Matches(c, output, outputs)));
    if (chosen) {
      updated[output.Id] = output.Name;
    }
    _chosen = updated;
    try {
      Directory.CreateDirectory(Log.Dir);
      File.WriteAllText(FilePath,
          JsonSerializer.Serialize(new State { Outputs = updated }, JsonOptions));
    } catch (Exception e) {
      Log.Write("Saving keepalive.json: " + e.Message);
    }
    Log.Write($"Keep-alive: {output.Name} {(chosen ? "added" : "removed")}");
  }

  private static bool Matches(KeyValuePair<string, string> chosen, Audio.Device output,
      List<Audio.Device> outputs) {
    return chosen.Key == output.Id ||
        (chosen.Value == output.Name && outputs.All(o => o.Id != chosen.Key));
  }
}

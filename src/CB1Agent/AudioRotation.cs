using System.Text.Json;

namespace CB1Agent;

/// <summary>
/// Audio outputs the user left out of the rotation from the tray menu, stored by device id in
/// %APPDATA%\CB1Agent\audio.json. Outputs are in the rotation unless listed here, so new devices
/// join it automatically. The names are only kept to make the file readable.
/// </summary>
internal sealed class AudioRotation {
  private sealed class State {
    public Dictionary<string, string> Excluded { get; set; } = new();
  }

  private static readonly string FilePath = Path.Combine(Log.Dir, "audio.json");
  private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

  private readonly State _state;

  public AudioRotation() {
    try {
      _state = File.Exists(FilePath)
          ? JsonSerializer.Deserialize<State>(File.ReadAllText(FilePath)) ?? new()
          : new();
      _state.Excluded ??= new();
    } catch (Exception e) {
      Log.Write("Invalid audio.json: " + e.Message);
      _state = new();
    }
  }

  public bool IsExcluded(Audio.Device device) {
    return _state.Excluded.ContainsKey(device.Id);
  }

  public void SetIncluded(Audio.Device device, bool included) {
    if (included) {
      _state.Excluded.Remove(device.Id);
    } else {
      _state.Excluded[device.Id] = device.Name;
    }
    Save();
    Log.Write($"Audio rotation: {device.Name} {(included ? "included" : "excluded")}");
  }

  private void Save() {
    try {
      Directory.CreateDirectory(Log.Dir);
      File.WriteAllText(FilePath, JsonSerializer.Serialize(_state, JsonOptions));
    } catch (Exception e) {
      Log.Write("Saving audio.json: " + e.Message);
    }
  }
}

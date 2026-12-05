using System.Text.Json;

namespace CB1Agent;

/// <summary>
/// User settings loaded from config.json next to the executable. JSON comments and trailing
/// commas are allowed. See config.json for the list of controls and actions.
/// </summary>
internal sealed class Config {
  private static readonly JsonSerializerOptions JsonOptions = new() {
    IncludeFields = true,
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
  };

  /// <summary>How long (ms) a slot button must be held to pin the active window.</summary>
  public int HoldMs = 600;
  /// <summary>Control name (btn1..btn26, hat1..hat8) to action name.</summary>
  public Dictionary<string, string> Bindings = new(StringComparer.OrdinalIgnoreCase);
  public string[] DesktopColors = { "#0000FF", "#00FF00", "#FF00FF", "#FF8000" };
  public string GameColor = "#FF0000";
  public string DisabledColor = "#000000";
  public string PinBlinkColor = "#FFFFFF";
  public bool SlotLaunchIfMissing = true;
  /// <summary>Tapping a slot whose window is in front hides it, or goes back.</summary>
  public bool SlotTapHides = true;
  public bool CreateMissingDesktops = true;
  public bool ShowOsd = true;
  public string[] AudioExclude = Array.Empty<string>();
  public string[] GameFolders = Array.Empty<string>();
  public string[] GameExes = Array.Empty<string>();
  public string[] GameExcludes = Array.Empty<string>();

  public static string FilePath => Path.Combine(AppContext.BaseDirectory, "config.json");

  public static Config Load() {
    Config config = JsonSerializer.Deserialize<Config>(File.ReadAllText(FilePath), JsonOptions)
        ?? new Config();
    config.Bindings = new Dictionary<string, string>(config.Bindings,
        StringComparer.OrdinalIgnoreCase);
    return config;
  }

  /// <summary>Parses "#RRGGBB" (or a color name). Invalid values become white.</summary>
  public static Color ParseColor(string value) {
    try {
      return ColorTranslator.FromHtml(value);
    } catch (Exception) {
      return Color.White;
    }
  }

  /// <summary>The action bound to a control, or null.</summary>
  public string Binding(string control) {
    return Bindings.TryGetValue(control, out string action) ? action : null;
  }
}

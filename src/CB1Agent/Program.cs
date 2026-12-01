using System.Reflection;
using System.Text;

namespace CB1Agent;

internal static class Program {
  public static readonly string Version =
      Assembly.GetExecutingAssembly().GetName().Version?.ToString(2) ?? "?";

  [STAThread]
  private static void Main(string[] args) {
    if (args.Contains("--selftest")) {
      SelfTest();
      return;
    }

    using var mutex = new Mutex(true, @"Local\CB1Agent", out bool isFirstInstance);
    if (!isFirstInstance) {
      return;  // Another instance is already running.
    }

    Application.ThreadException += (_, e) => Log.Write("UI EXC " + e.Exception);
    AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("FATAL " + e.ExceptionObject);

    ApplicationConfiguration.Initialize();
    Application.Run(new Agent());
  }

  /// <summary>
  /// Read-only diagnostics, written to selftest.txt next to the executable. Useful to check that
  /// the undocumented Windows interfaces work on this build without touching the device.
  /// </summary>
  private static void SelfTest() {
    var output = new StringBuilder();
    void Check(string name, Func<object> test) {
      try {
        output.AppendLine($"OK   {name}: {test()}");
      } catch (Exception e) {
        output.AppendLine($"FAIL {name}: {e.GetType().Name} {e.Message}");
      }
    }

    Check("version", () => Version);
    Check("config", () => Config.Load().Bindings.Count + " bindings");
    Check("audio outputs", () => string.Join(" | ", Audio.Outputs().Select(o => o.Name)));
    Check("audio rotation (+ in, - out)", () => {
      var rotation = new AudioRotation();
      return string.Join(" | ", Audio.Outputs().Select(
          o => (rotation.IsExcluded(o) ? "-" : "+") + o.Name));
    });
    Check("desktops",
        () => $"{VirtualDesktops.Count()} (current: {VirtualDesktops.CurrentIndex() + 1})");
    Check("windows on current desktop", () => string.Join(" | ",
        WindowUtil.TopLevelWindows(true).Take(8).Select(WindowUtil.Describe)));
    Check("views (pinned to all desktops)", () => string.Join(" | ",
        WindowUtil.TopLevelWindows(true).Take(4)
            .Select(w => WindowUtil.Describe(w) + "=" + VirtualDesktops.IsPinned(w))));
    Check("game", () => new GameDetector().Check(Config.Load()) ?? "none");
    File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "selftest.txt"), output.ToString());
  }
}

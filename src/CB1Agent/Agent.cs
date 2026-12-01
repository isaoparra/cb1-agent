using System.Diagnostics;
using Timer = System.Windows.Forms.Timer;

namespace CB1Agent;

/// <summary>
/// The background agent: tray icon, input handling, action dispatch and LED state.
/// </summary>
internal sealed class Agent : ApplicationContext {
  // HANDLE is also the CB1's on-device lighting "shift" key (HANDLE + knob = color/brightness).
  private const int HandleButton = 1;
  private const int FirstKnobButton = 21;
  // The joystick must stay still this long before its direction is acted upon.
  private const int HatSettleMs = 70;
  // Minimum interval between repeated knob actions.
  private const int RepeatGuardMs = 120;
  // Window during which joystick up/down keeps cycling through the same window list.
  private const int CycleSessionMs = 1500;
  // Move modifier: a press shorter than this arms a one-shot that lasts ModifierOneShotMs.
  private const int ModifierTapMs = 400;
  private const int ModifierOneShotMs = 3000;
  private const int BlinkSteps = 4;

  private const string MoveModifier = "modifier.move";
  private const string SlotPrefix = "slot:";
  private const string GotoPrefix = "desktop.goto:";
  private const string MoveToPrefix = "window.moveTo:";

  private static readonly HashSet<string> RepeatGuarded = new() {
    "audio.output.next", "audio.output.prev", "window.next", "window.prev",
    "desktop.next", "desktop.prev", "camera.next", "camera.prev",
  };

  private readonly Cb1Device _device = new();
  private readonly Slots _slots = new();
  private readonly GameDetector _games = new();
  private readonly Osd _osd = new();
  private readonly AudioRotation _audioRotation = new();
  private readonly NotifyIcon _tray;
  private readonly ToolStripMenuItem _stateItem;
  private readonly ToolStripMenuItem _audioMenu;

  private readonly Timer _hatTimer = new() { Interval = HatSettleMs };
  private readonly Timer _desktopTimer = new() { Interval = 300 };
  private readonly Timer _gameTimer = new() { Interval = 2000 };
  private readonly Timer _blinkTimer = new() { Interval = 110 };

  private readonly Dictionary<int, long> _slotPressedAt = new();
  private readonly Dictionary<string, long> _lastActionAt = new();

  private Config _config;
  private bool _enabled = true;
  private string _game;          // Detected game, or null.
  private string _gameOverride;  // Game the user chose to ignore with "agent.enable".
  private int _desktop = -1;

  private bool _handleHeld;
  private bool _handleUsedForLighting;

  private bool _moveHeld;
  private long _moveDownAt;
  private long _moveOneShotUntil;

  private int _hatPending;
  private int _hatFiredThisDeflection;

  private List<IntPtr> _cycleList;
  private int _cycleIndex;
  private long _cycleAt;
  private int _blinkStep;

  private static long Now => Environment.TickCount64;

  private bool Active => _enabled && (_game == null || _game == _gameOverride);

  private bool MoveMode => _moveHeld || Now < _moveOneShotUntil;

  public Agent() {
    _config = Config.Load();

    _stateItem = new ToolStripMenuItem("Active") { Enabled = false };
    var menu = new ContextMenuStrip();
    menu.Items.Add(new ToolStripMenuItem($"CB1 Agent {Program.Version}") { Enabled = false });
    menu.Items.Add(_stateItem);
    menu.Items.Add(new ToolStripSeparator());
    menu.Items.Add("Enable / disable", null, (_, _) => SetEnabled(!_enabled));
    _audioMenu = new ToolStripMenuItem("Audio outputs in rotation");
    _audioMenu.DropDownItems.Add("(loading)");  // Gives the item its submenu arrow.
    _audioMenu.DropDownOpening += (_, _) => FillAudioMenu();
    // Keep the submenu open while ticking several outputs.
    _audioMenu.DropDown.Closing += (_, e) =>
        e.Cancel = e.CloseReason == ToolStripDropDownCloseReason.ItemClicked;
    menu.Closing += (_, e) => e.Cancel =
        e.CloseReason == ToolStripDropDownCloseReason.ItemClicked && _audioMenu.DropDown.Visible;
    menu.Items.Add(_audioMenu);
    menu.Items.Add("Reload configuration", null, (_, _) => ReloadConfig());
    menu.Items.Add("Open config.json", null, (_, _) => OpenWithShell(Config.FilePath));
    menu.Items.Add("Open data folder (slots, log)", null, (_, _) => OpenWithShell(Log.Dir));
    menu.Items.Add(new ToolStripSeparator());
    menu.Items.Add("Exit", null, (_, _) => ExitThread());
    _tray = new NotifyIcon {
      Icon = SystemIcons.Application,
      Text = "CB1 Agent",
      Visible = true,
      ContextMenuStrip = menu,
    };

    _device.ButtonDown += OnButtonDown;
    _device.ButtonUp += OnButtonUp;
    _device.HatChanged += OnHat;
    _device.DeviceSeen += () => {
      _desktop = -1;
      PollDesktop();
      UpdateLed();
    };
    _device.Start();

    _hatTimer.Tick += (_, _) => {
      _hatTimer.Stop();
      FireHat();
    };
    _desktopTimer.Tick += (_, _) => PollDesktop();
    _gameTimer.Tick += (_, _) => PollGame();
    _blinkTimer.Tick += (_, _) => BlinkStep();
    _desktopTimer.Start();
    _gameTimer.Start();
    PollGame();

    Log.Write($"Agent {Program.Version} started");
  }

  private static void OpenWithShell(string path) {
    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
  }

  // ---------------------------------------------------------------- Input

  private void OnButtonDown(int button) {
    if (button == HandleButton) {
      _handleHeld = true;
      _handleUsedForLighting = false;
    } else if (_handleHeld && button >= FirstKnobButton) {
      _handleUsedForLighting = true;  // HANDLE + knob adjusts the CB1 lighting; ignore it.
      return;
    }

    string action = _config.Binding("btn" + button);
    if (action == null) {
      return;
    }
    if (action.StartsWith(SlotPrefix)) {
      _slotPressedAt[button] = Now;  // Slots act on release (tap vs. hold).
      return;
    }
    if (action == MoveModifier) {
      _moveHeld = true;
      _moveDownAt = Now;
      _moveOneShotUntil = 0;
      if (Active) {
        ShowOsd("↔ Move window mode: use the joystick", Color.Gold);
      }
      return;
    }
    Execute(action);
  }

  private void OnButtonUp(int button) {
    string action = _config.Binding("btn" + button);
    if (_slotPressedAt.Remove(button, out long pressedAt)) {
      bool lightingCombo = button == HandleButton && _handleUsedForLighting;
      if (!lightingCombo && action != null &&
          int.TryParse(action.AsSpan(SlotPrefix.Length), out int slot)) {
        if (Now - pressedAt >= _config.HoldMs) {
          PinSlot(slot);
        } else {
          GoSlot(slot);
        }
      }
    }
    if (button == HandleButton) {
      _handleHeld = false;
    }
    if (action == MoveModifier && _moveHeld) {
      _moveHeld = false;
      // A short tap (or a latching button that only sends a pulse) arms a one-shot.
      if (Now - _moveDownAt < ModifierTapMs) {
        _moveOneShotUntil = Now + ModifierOneShotMs;
      }
    }
  }

  /// <summary>In move mode, desktop actions become "move the active window" actions.</summary>
  private string ApplyMoveMode(string action) {
    if (!MoveMode) {
      return action;
    }
    string moved = action switch {
      "desktop.next" => "window.moveNext",
      "desktop.prev" => "window.movePrev",
      _ when action.StartsWith(GotoPrefix) => MoveToPrefix + action[GotoPrefix.Length..],
      _ => null,
    };
    if (moved == null) {
      return action;
    }
    _moveOneShotUntil = 0;
    return moved;
  }

  private void OnHat(int direction) {
    _hatTimer.Stop();
    if (direction == 0) {
      _hatPending = 0;
      _hatFiredThisDeflection = 0;
      return;
    }
    // Act once per deflection; ignore passing through neighbouring diagonals.
    if (_hatFiredThisDeflection != 0) {
      return;
    }
    _hatPending = direction;
    _hatTimer.Start();
  }

  private void FireHat() {
    if (_hatPending == 0) {
      return;
    }
    _hatFiredThisDeflection = _hatPending;
    string action = _config.Binding("hat" + _hatPending);
    if (action != null) {
      Execute(ApplyMoveMode(action));
    }
  }

  // -------------------------------------------------------------- Actions

  private void Execute(string action) {
    bool alwaysAllowed = action is "agent.enable" or "agent.disable";
    if (!alwaysAllowed && !Active) {
      return;
    }
    if (RepeatGuarded.Contains(action)) {
      if (_lastActionAt.TryGetValue(action, out long last) && Now - last < RepeatGuardMs) {
        return;
      }
      _lastActionAt[action] = Now;
    }

    try {
      Dispatch(action);
    } catch (Exception e) {
      Log.Write($"Action {action} failed: {e}");
      ShowOsd($"⚠ {action}: {e.Message}", Color.OrangeRed);
    }
  }

  private void Dispatch(string action) {
    switch (action) {
      case "audio.output.next":
      case "audio.output.prev":
        string output = Audio.CycleOutput(action.EndsWith("next") ? 1 : -1, InAudioRotation);
        ShowOsd("🔊 " + (output ?? "No audio outputs in the rotation"), Color.DeepSkyBlue);
        break;
      case "audio.mute.toggle":
        bool muted = Audio.ToggleOutputMute();
        ShowOsd(muted ? "🔇 Audio muted" : "🔊 Audio on", Color.DeepSkyBlue);
        break;
      case "mic.mute.toggle":
        ShowMicOsd(Audio.SetMicMute(null));
        break;
      case "mic.on":
        ShowMicOsd(Audio.SetMicMute(false));
        break;
      case "mic.off":
        ShowMicOsd(Audio.SetMicMute(true));
        break;

      case "window.next":
        CycleWindow(+1);
        break;
      case "window.prev":
        CycleWindow(-1);
        break;

      case "desktop.next":
        VirtualDesktops.Step(+1);
        PollDesktop();
        break;
      case "desktop.prev":
        VirtualDesktops.Step(-1);
        PollDesktop();
        break;

      case "window.moveNext":
      case "window.movePrev": {
        IntPtr window = WindowUtil.ForegroundRoot();
        string title = WindowUtil.Describe(window);
        int target = VirtualDesktops.MoveWindowStep(window, action.EndsWith("Next") ? 1 : -1);
        ShowOsd($"↔ {title} → desktop {target + 1}", DesktopColor(target));
        break;
      }
      case "window.pinAll.toggle": {
        IntPtr window = WindowUtil.ForegroundRoot();
        string title = WindowUtil.Describe(window);
        bool pinned = VirtualDesktops.TogglePinned(window);
        ShowOsd(pinned ? $"📌 {title}: on all desktops" : $"{title}: this desktop only",
            Color.Gold);
        break;
      }

      case "session.lock":
        Native.LockWorkStation();
        break;
      case "desktop.showToggle":
        Native.SendKeyCombo(Native.VkLWin, Native.VkD);
        break;

      case "agent.enable":
        if (_game != null) {
          _gameOverride = _game;
        }
        SetEnabled(true);
        break;
      case "agent.disable":
        SetEnabled(false);
        break;

      case "camera.next":
      case "camera.prev":
      case "camera.on":
      case "camera.off":
        ShowOsd("📷 Cameras: not implemented yet", Color.Gray);
        break;

      default:
        if (action.StartsWith(GotoPrefix) &&
            int.TryParse(action.AsSpan(GotoPrefix.Length), out int desktop)) {
          VirtualDesktops.GoTo(desktop - 1, _config.CreateMissingDesktops);
          PollDesktop();
        } else if (action.StartsWith(MoveToPrefix) &&
                   int.TryParse(action.AsSpan(MoveToPrefix.Length), out int moveTo)) {
          IntPtr window = WindowUtil.ForegroundRoot();
          string title = WindowUtil.Describe(window);
          VirtualDesktops.MoveWindowTo(window, moveTo - 1, _config.CreateMissingDesktops);
          ShowOsd($"↔ {title} → desktop {moveTo}", DesktopColor(moveTo - 1));
        } else {
          Log.Write("Unknown action: " + action);
        }
        break;
    }
  }

  private bool ExcludedByConfig(Audio.Device output) {
    return _config.AudioExclude.Any(
        x => output.Name.Contains(x, StringComparison.OrdinalIgnoreCase));
  }

  private bool InAudioRotation(Audio.Device output) {
    return !ExcludedByConfig(output) && !_audioRotation.IsExcluded(output);
  }

  /// <summary>Lists the active outputs as check boxes; ticked outputs are in the rotation.</summary>
  private void FillAudioMenu() {
    ToolStripItemCollection items = _audioMenu.DropDownItems;
    items.Clear();
    List<Audio.Device> outputs;
    string current;
    try {
      outputs = Audio.Outputs();
      current = Audio.DefaultOutputId();
    } catch (Exception e) {
      Log.Write("Audio menu: " + e);
      items.Add(new ToolStripMenuItem("⚠ " + e.Message) { Enabled = false });
      return;
    }
    if (outputs.Count == 0) {
      items.Add(new ToolStripMenuItem("No active audio outputs") { Enabled = false });
      return;
    }
    foreach (Audio.Device output in outputs) {
      // Outputs that share a name get the end of their id so they can be told apart.
      bool duplicate = outputs.Count(o => o.Name == output.Name) > 1;
      string text = duplicate ? $"{output.Name}  [{output.Id[^8..]}]" : output.Name;
      if (output.Id == current) {
        text += "  (current)";
      }
      var item = new ToolStripMenuItem(text);
      if (ExcludedByConfig(output)) {
        item.Text += "  — excluded in config.json";
        item.Enabled = false;
      } else {
        item.Checked = !_audioRotation.IsExcluded(output);
        item.Click += (_, _) => {
          item.Checked = !item.Checked;
          _audioRotation.SetIncluded(output, item.Checked);
        };
      }
      items.Add(item);
    }
  }

  private void ShowMicOsd(bool muted) {
    ShowOsd(muted ? "🎙 Microphone off" : "🎙 Microphone on",
        muted ? Color.OrangeRed : Color.LimeGreen);
  }

  private void CycleWindow(int direction) {
    if (_cycleList == null || Now - _cycleAt > CycleSessionMs) {
      _cycleList = WindowUtil.TopLevelWindows(currentDesktopOnly: true);
      _cycleIndex = 0;
    }
    _cycleAt = Now;
    _cycleList.RemoveAll(h => !Native.IsWindow(h));
    int count = _cycleList.Count;
    if (count < 2) {
      return;
    }
    _cycleIndex = ((_cycleIndex + direction) % count + count) % count;
    IntPtr window = _cycleList[_cycleIndex];
    WindowUtil.Activate(window);
    ShowOsd($"🗔 {WindowUtil.Describe(window)}  ({_cycleIndex + 1}/{count})", Color.White);
  }

  private void PinSlot(int slot) {
    if (!Active) {
      return;
    }
    string title = _slots.Pin(slot);
    if (title == null) {
      ShowOsd($"Button {slot}: no window to pin", Color.OrangeRed);
      return;
    }
    ShowOsd($"📌 Button {slot} → {title}", Config.ParseColor(_config.PinBlinkColor));
    Blink();
  }

  private void GoSlot(int slot) {
    if (!Active) {
      return;
    }
    try {
      switch (_slots.Go(slot, _config.SlotLaunchIfMissing, out string name)) {
        case Slots.GoResult.Empty:
          ShowOsd($"Button {slot} is empty — hold it to pin the active window", Color.Gray);
          break;
        case Slots.GoResult.Launched:
          ShowOsd($"🚀 Launching {name}", Color.White);
          break;
        case Slots.GoResult.NotFound:
          ShowOsd($"Button {slot}: {name} is not running", Color.OrangeRed);
          break;
      }
    } catch (Exception e) {
      Log.Write($"Slot {slot}: {e}");
      ShowOsd($"⚠ Button {slot}: {e.Message}", Color.OrangeRed);
    }
  }

  // ------------------------------------------------- State, LED and OSD

  private void SetEnabled(bool enabled) {
    _enabled = enabled;
    ShowOsd(enabled ? "✅ Control enabled" : "⛔ Control disabled",
        enabled ? Color.LimeGreen : Color.OrangeRed);
    UpdateState();
  }

  private void PollDesktop() {
    int index;
    try {
      index = VirtualDesktops.CurrentIndex();
    } catch (Exception e) {
      Log.Write("CurrentIndex: " + e.Message);
      return;
    }
    if (index == _desktop) {
      return;
    }
    bool first = _desktop < 0;
    _desktop = index;
    UpdateLed();
    if (!first && Active) {
      ShowOsd($"🖥 Desktop {index + 1}", DesktopColor(index));
    }
  }

  private void PollGame() {
    string game;
    try {
      game = _games.Check(_config);
    } catch (Exception e) {
      Log.Write("GameDetector: " + e.Message);
      return;
    }
    if (game == _game) {
      return;
    }
    _game = game;
    if (game == null) {
      _gameOverride = null;
    }
    Log.Write(game == null ? "Game closed" : "Game detected: " + game);
    if (game != null && game != _gameOverride) {
      ShowOsd($"🎮 Game detected: {game} — control paused", Config.ParseColor(_config.GameColor));
    } else if (game == null && _enabled) {
      ShowOsd("🎮 Game closed — control active", Color.LimeGreen);
    }
    UpdateState();
  }

  private void UpdateState() {
    string state = !_enabled ? "Disabled" : !Active ? $"Paused (game: {_game})" : "Active";
    _stateItem.Text = state;
    string tip = "CB1 Agent — " + state;
    _tray.Text = tip.Length > 63 ? tip[..63] : tip;  // NotifyIcon limit.
    UpdateLed();
  }

  private Color DesktopColor(int index) {
    return index >= 0 && index < _config.DesktopColors.Length
        ? Config.ParseColor(_config.DesktopColors[index])
        : Color.White;
  }

  private Color CurrentColor() {
    if (!_enabled) {
      return Config.ParseColor(_config.DisabledColor);
    }
    return Active ? DesktopColor(_desktop) : Config.ParseColor(_config.GameColor);
  }

  private void UpdateLed() {
    if (_blinkTimer.Enabled) {
      return;  // The blink restores the current color when it finishes.
    }
    _device.SetColor(CurrentColor());
  }

  private void Blink() {
    _blinkStep = 0;
    _blinkTimer.Start();
    BlinkStep();
  }

  private void BlinkStep() {
    if (_blinkStep >= BlinkSteps) {
      _blinkTimer.Stop();
      UpdateLed();
      return;
    }
    bool on = _blinkStep % 2 == 0;
    _device.SetColor(on ? Config.ParseColor(_config.PinBlinkColor) : CurrentColor());
    _blinkStep++;
  }

  private void ShowOsd(string text, Color accent) {
    if (_config.ShowOsd) {
      _osd.Flash(text, accent);
    }
  }

  private void ReloadConfig() {
    try {
      _config = Config.Load();
      ShowOsd("⚙ Configuration reloaded", Color.White);
      UpdateLed();
    } catch (Exception e) {
      ShowOsd("⚠ config.json: " + e.Message, Color.OrangeRed);
      Log.Write("Config: " + e);
    }
  }

  protected override void ExitThreadCore() {
    _tray.Visible = false;
    _tray.Dispose();
    _device.Dispose();
    Log.Write("Agent stopped");
    base.ExitThreadCore();
  }
}

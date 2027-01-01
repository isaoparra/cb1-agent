namespace CB1Agent;

/// <summary>
/// Tray submenu that lists the active audio outputs as check boxes. It is refilled each time it
/// opens and stays open while several outputs are ticked.
/// </summary>
internal sealed class OutputMenu : ToolStripMenuItem {
  private readonly Func<Audio.Device, bool> _isChecked;
  private readonly Action<Audio.Device, bool> _setChecked;
  private readonly Func<Audio.Device, string> _lockedReason;

  /// <param name="text">Text of the submenu.</param>
  /// <param name="isChecked">Whether an output is ticked.</param>
  /// <param name="setChecked">Called when the user ticks or unticks an output.</param>
  /// <param name="lockedReason">Why an output cannot be changed, or null if it can.</param>
  public OutputMenu(string text, Func<Audio.Device, bool> isChecked,
      Action<Audio.Device, bool> setChecked, Func<Audio.Device, string> lockedReason = null)
      : base(text) {
    _isChecked = isChecked;
    _setChecked = setChecked;
    _lockedReason = lockedReason ?? (_ => null);
    DropDownItems.Add("(loading)");  // Gives the item its submenu arrow.
    DropDownOpening += (_, _) => Fill();
    DropDown.Closing += (_, e) =>
        e.Cancel = e.CloseReason == ToolStripDropDownCloseReason.ItemClicked;
  }

  internal void Fill() {
    DropDownItems.Clear();
    try {
      List<Audio.Device> outputs = Audio.Outputs();
      string current = Audio.DefaultOutputId();
      foreach (Audio.Device output in outputs) {
        DropDownItems.Add(CreateItem(output, outputs, current));
      }
      if (outputs.Count == 0) {
        DropDownItems.Add(new ToolStripMenuItem("No active audio outputs") { Enabled = false });
      }
    } catch (Exception e) {
      Log.Write("Audio menu: " + e);
      DropDownItems.Add(new ToolStripMenuItem("⚠ " + e.Message) { Enabled = false });
    }
  }

  private ToolStripMenuItem CreateItem(Audio.Device output, List<Audio.Device> outputs,
      string current) {
    // Outputs that share a name get the end of their id so they can be told apart.
    bool duplicate = outputs.Count(o => o.Name == output.Name) > 1;
    string text = duplicate ? $"{output.Name}  [{output.Id[^8..]}]" : output.Name;
    if (output.Id == current) {
      text += "  (current)";
    }
    var item = new ToolStripMenuItem(text);
    string locked = _lockedReason(output);
    if (locked != null) {
      item.Text += "  — " + locked;
      item.Enabled = false;
      return item;
    }
    item.Checked = _isChecked(output);
    item.Click += (_, _) => {
      item.Checked = !item.Checked;
      _setChecked(output, item.Checked);
    };
    return item;
  }
}

internal sealed class MonitorPicker : FlowLayoutPanel
{
    const int IconWidth = 34, IconHeight = 34, Gap = 2;
    readonly ToolTip tips = new();
    readonly List<ActionButton> choices = [];
    readonly ActionButton more;
    readonly bool graphite;
    MonitorInfo[] monitors = [];
    int selected = -1;
    int slots = int.MaxValue;

    internal event Action<int>? Picked;
    internal event Action? MoreRequested;

    internal MonitorPicker(bool inline,bool graphite=false)
    {
        this.graphite=graphite;
        AutoSize = inline;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        WrapContents = !inline;
        Margin = Padding.Empty;
        Padding = Padding.Empty;
        Visible = false;
        AccessibleName = "Απομακρυσμένες οθόνες";
        more = CreateButton("…", "Περισσότερες οθόνες");
        more.Name = "MonitorOverflow";
        more.TabIndex = int.MaxValue;
        more.Visible = false;
        more.Click += (_, _) => MoreRequested?.Invoke();
        tips.SetToolTip(more, "Επιλογή από όλες τις οθόνες");
        Controls.Add(more);
    }

    internal static string Number(int index) => (index+1).ToString(System.Globalization.CultureInfo.InvariantCulture);

    internal int FitSlots(int width) => Math.Max(1, width / (LogicalToDeviceUnits(IconWidth) + LogicalToDeviceUnits(Gap)));

    internal int GridHeight(int width)
    {
        int perRow = FitSlots(width);
        return (monitors.Length + perRow - 1) / perRow * (LogicalToDeviceUnits(IconHeight) + LogicalToDeviceUnits(Gap));
    }

    internal void SetSlots(int count)
    {
        count = Math.Max(1, count);
        if (slots == count) return;
        slots = count;
        RefreshChoices();
    }

    internal void SetMonitors(MonitorInfo[] value, int index)
    {
        SuspendLayout();
        try {
            if (!ReferenceEquals(monitors, value)) {
                foreach (var button in choices) {
                    tips.SetToolTip(button, null);
                    button.Dispose();
                }
                choices.Clear();
                monitors = value;
                foreach (var monitor in monitors) {
                    string label = Number(monitor.Index);
                    var button = CreateButton(label, $"Οθόνη {label}");
                    button.Name = "Monitor" + label;
                    button.TabIndex = monitor.Index;
                    button.Glyph = ButtonGlyph.Monitor;
                    button.Click += (_, _) => Picked?.Invoke(monitor.Index);
                    tips.SetToolTip(button, $"Οθόνη {label} · {monitor.Width}×{monitor.Height}");
                    choices.Add(button);
                    Controls.Add(button);
                }
                Controls.SetChildIndex(more, Controls.Count - 1);
            }
            selected = index;
            RefreshChoices();
            Visible = monitors.Length > 0;
        } finally { ResumeLayout(true); }
    }

    void RefreshChoices()
    {
        bool overflow = choices.Count > slots;
        int shown = overflow ? slots - 1 : choices.Count;
        for (int i = 0; i < choices.Count; i++) {
            var button = choices[i];
            // Keep the selected monitor visible when only some icons can fit in the bar.
            button.Visible = i < shown && (selected < shown || i < shown - 1) ||
                (shown > 0 && i == selected);
            button.BackColor = i == selected ? (graphite?Theme.GraphiteSelected:Theme.Selected) :
                (graphite?Theme.GraphiteButton:Theme.Button);
            button.AccessibleDescription = i == selected ? "Επιλεγμένη οθόνη" : null;
        }
        // Distinguish display overflow from the adjacent compact actions menu.
        if(overflow&&more.SessionGlass)more.Text=$"+{choices.Count-shown}";
        more.Visible = overflow;
    }

    ActionButton CreateButton(string label, string description) => new() {
        Text = label, AccessibleName = description, AutoSize = false, Padding = Padding.Empty,
        GraphiteStyle=graphite,SessionGlass=!graphite,BackColor=graphite?Theme.GraphiteButton:Theme.Button,
        ForeColor=graphite?Theme.GraphiteText:Theme.Text,
        Size = new Size(LogicalToDeviceUnits(IconWidth), LogicalToDeviceUnits(IconHeight)),
        MinimumSize = Size.Empty, Margin = new Padding(0, 0, LogicalToDeviceUnits(Gap), LogicalToDeviceUnits(Gap))
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing) tips.Dispose();
        base.Dispose(disposing);
    }
}

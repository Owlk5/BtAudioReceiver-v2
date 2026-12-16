namespace BtAudioReceiver;

/// <summary>
/// The main window: status, paired iPhones with Connect/Disconnect, output device, volume and settings.
/// Closing it only hides it; the receiver keeps running in the tray.
/// </summary>
internal sealed class MainForm : Form
{
    private const int ContentWidth = 440;

    private readonly ConnectionManager _manager;
    private readonly AudioOutput _audio;
    private readonly Settings _settings;
    private readonly Func<string, Task> _switchOutput;
    private readonly Func<(string Text, TrayState State)> _status;
    private readonly Action _exit;

    private readonly PictureBox _statusIcon;
    private readonly Label _statusLabel;
    private readonly Label _pcName;
    private readonly FlowLayoutPanel _devicesPanel;
    private readonly ComboBox _outputs;
    private readonly TrackBar _volume;
    private readonly Label _volumeLabel;
    private readonly CheckBox _mute;
    private readonly CheckBox _receiverOn;
    private readonly CheckBox _startup;
    private readonly CheckBox _autoConnect;
    private readonly CheckBox _autoReconnect;
    private readonly CheckBox _reconnectAfterSwitch;
    private readonly CheckBox _notifications;
    private readonly System.Windows.Forms.Timer _pollTimer;

    private List<string> _outputIds = new();
    private bool _syncing;
    private bool _refreshPending;

    public MainForm(
        ConnectionManager manager,
        AudioOutput audio,
        Settings settings,
        Func<string, Task> switchOutput,
        Func<(string Text, TrayState State)> status,
        Action exit)
    {
        _manager = manager;
        _audio = audio;
        _settings = settings;
        _switchOutput = switchOutput;
        _status = status;
        _exit = exit;

        Text = "Bluetooth Audio Receiver";
        Icon = TrayIcons.For(TrayState.Off);
        Font = new Font("Segoe UI", 9.75f);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        BackColor = SystemColors.Control;

        var root = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(16),
            Location = new Point(0, 0),
        };
        Controls.Add(root);

        // ---- Status
        _statusIcon = new PictureBox { Size = new Size(32, 32), SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(0, 0, 10, 0) };
        _statusLabel = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(ContentWidth - 45, 0),
            Font = new Font(Font.FontFamily, 12f, FontStyle.Bold),
            Margin = new Padding(0, 4, 0, 0),
        };
        var statusRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        statusRow.Controls.Add(_statusIcon);
        statusRow.Controls.Add(_statusLabel);
        root.Controls.Add(statusRow);

        _pcName = new Label { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(42, 2, 0, 0) };
        root.Controls.Add(_pcName);

        // ---- Devices
        root.Controls.Add(Header("Your iPhone"));
        _devicesPanel = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            MinimumSize = new Size(ContentWidth, 0),
            Margin = new Padding(0),
        };
        root.Controls.Add(_devicesPanel);

        var pair = new Button { Text = "Pair a new iPhone...", AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
        pair.Click += (_, _) => TrayApp.OpenUri("ms-settings:bluetooth");
        root.Controls.Add(pair);

        // ---- Output
        root.Controls.Add(Header("Play through"));
        _outputs = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = ContentWidth, Margin = new Padding(0) };
        _outputs.SelectedIndexChanged += async (_, _) =>
        {
            if (_syncing || _outputs.SelectedIndex < 0 || _outputs.SelectedIndex >= _outputIds.Count) return;
            await _switchOutput(_outputIds[_outputs.SelectedIndex]);
            RequestRefresh();
        };
        root.Controls.Add(_outputs);

        _volume = new TrackBar
        {
            Minimum = 0,
            Maximum = 100,
            TickStyle = TickStyle.None,
            AutoSize = false,
            Size = new Size(260, 30),
            SmallChange = 2,
            LargeChange = 10,
            Margin = new Padding(0, 6, 0, 0),
        };
        _volume.ValueChanged += (_, _) =>
        {
            if (_syncing) return;
            _audio.Volume = _volume.Value;
            _volumeLabel!.Text = $"Volume {_volume.Value}%";
        };
        _volumeLabel = new Label { AutoSize = true, Margin = new Padding(6, 10, 0, 0) };
        _mute = new CheckBox { Text = "Mute", AutoSize = true, Margin = new Padding(12, 9, 0, 0) };
        _mute.CheckedChanged += (_, _) => { if (!_syncing) _audio.Muted = _mute.Checked; };
        var volumeRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        volumeRow.Controls.Add(_volume);
        volumeRow.Controls.Add(_volumeLabel);
        volumeRow.Controls.Add(_mute);
        root.Controls.Add(volumeRow);

        // ---- Settings
        root.Controls.Add(Header("Settings"));
        _receiverOn = Check("Receiver on (let my iPhone play through this PC)", async on => await _manager.SetReceiverOnAsync(on));
        _startup = Check("Start with Windows", StartupRegistration.Set);
        _autoConnect = Check("Connect automatically when the app starts and after sleep",
            on => { _settings.AutoConnect = on; _settings.Save(); });
        _autoReconnect = Check("Reconnect if the connection drops",
            on => { _settings.AutoReconnect = on; _settings.Save(); });
        _reconnectAfterSwitch = Check("Reconnect after changing the output device",
            on => { _settings.ReconnectAfterOutputSwitch = on; _settings.Save(); });
        _notifications = Check("Show notifications",
            on => { _settings.ShowNotifications = on; _settings.Save(); });
        foreach (var c in new[] { _receiverOn, _startup, _autoConnect, _autoReconnect, _reconnectAfterSwitch, _notifications })
            root.Controls.Add(c);

        // ---- Bottom
        var bottom = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 16, 0, 0) };
        var log = new Button { Text = "Open log file", AutoSize = true };
        log.Click += (_, _) => TrayApp.OpenUri(Log.FilePath);
        var exitButton = new Button { Text = "Exit app", AutoSize = true };
        exitButton.Click += (_, _) => _exit();
        bottom.Controls.Add(log);
        bottom.Controls.Add(exitButton);
        root.Controls.Add(bottom);

        root.Controls.Add(new Label
        {
            Text = "Closing this window keeps the receiver running in the tray (near the clock).",
            AutoSize = true,
            MaximumSize = new Size(ContentWidth, 0),
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 8, 0, 0),
        });

        _pollTimer = new System.Windows.Forms.Timer { Interval = 2000 };
        _pollTimer.Tick += (_, _) => { RefreshOutputs(); RefreshVolume(); };
    }

    /// <summary>Set when the app is really exiting, so closing is not turned into hiding.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool AllowClose { get; set; }

    /// <summary>Raised when the user closes the window and it goes to the tray.</summary>
    public event Action? HiddenToTray;

    public void ShowAndActivate()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
    }

    /// <summary>Coalesced, deferred refresh: safe to call from inside a button's own click handler.</summary>
    public void RequestRefresh()
    {
        if (!Visible || !IsHandleCreated || _refreshPending) return;
        _refreshPending = true;
        BeginInvoke(new Action(() =>
        {
            _refreshPending = false;
            if (!IsDisposed) RefreshAll();
        }));
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible)
        {
            RefreshAll();
            _pollTimer.Start();
        }
        else
        {
            _pollTimer.Stop();
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!AllowClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            HiddenToTray?.Invoke();
            return;
        }
        _pollTimer.Stop();
        base.OnFormClosing(e);
    }

    // ------------------------------------------------------------------ refresh

    private void RefreshAll()
    {
        var (text, state) = _status();
        _statusLabel.Text = text;
        var old = _statusIcon.Image;
        _statusIcon.Image = TrayIcons.For(state).ToBitmap();
        old?.Dispose();
        Icon = TrayIcons.For(state);
        _pcName.Text = $"Your iPhone sees this PC as \"{System.Net.Dns.GetHostName()}\"";

        RebuildDevices();
        RefreshOutputs();
        RefreshVolume();

        _syncing = true;
        _receiverOn.Checked = _manager.ReceiverOn;
        _startup.Checked = StartupRegistration.IsEnabled;
        _autoConnect.Checked = _settings.AutoConnect;
        _autoReconnect.Checked = _settings.AutoReconnect;
        _reconnectAfterSwitch.Checked = _settings.ReconnectAfterOutputSwitch;
        _notifications.Checked = _settings.ShowNotifications;
        _syncing = false;
    }

    private void RebuildDevices()
    {
        _devicesPanel.SuspendLayout();
        foreach (var c in _devicesPanel.Controls.Cast<Control>().ToList()) c.Dispose();
        _devicesPanel.Controls.Clear();

        var phones = _manager.Phones
            .OrderByDescending(_manager.IsAllowed)
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        if (phones.Count == 0)
        {
            _devicesPanel.Controls.Add(new Label
            {
                Text = "No paired iPhone yet. Click \"Pair a new iPhone...\", pair it in Windows Bluetooth settings, then come back here.",
                AutoSize = true,
                MaximumSize = new Size(ContentWidth, 0),
                Margin = new Padding(0, 0, 0, 4),
            });
        }

        foreach (var phone in phones) _devicesPanel.Controls.Add(DeviceCard(phone));
        _devicesPanel.ResumeLayout();
    }

    private Control DeviceCard(Phone p)
    {
        var allowed = _manager.IsAllowed(p);
        var card = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            MinimumSize = new Size(ContentWidth, 0),
            BackColor = SystemColors.Window,
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(8),
            Margin = new Padding(0, 0, 0, 6),
        };

        card.Controls.Add(new Label
        {
            Text = p.Name,
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold),
            Margin = new Padding(0),
        });

        var (statusText, statusColor) = !allowed
            ? ("Paired, but not allowed to play through this PC", SystemColors.GrayText)
            : p.State switch
            {
                PhoneState.Connected => ("Connected. Audio from this iPhone plays on this PC", Color.FromArgb(22, 128, 61)),
                PhoneState.Connecting => ("Connecting...", SystemColors.ControlText),
                PhoneState.Ready => ("Ready. Click Connect, or pick this PC as the audio output on the iPhone", Color.FromArgb(37, 99, 235)),
                _ => ("Off", SystemColors.GrayText),
            };
        card.Controls.Add(new Label
        {
            Text = statusText,
            ForeColor = statusColor,
            AutoSize = true,
            MaximumSize = new Size(ContentWidth - 20, 0),
            Margin = new Padding(0, 2, 0, 0),
        });

        if (p.LastError is { } error)
        {
            card.Controls.Add(new Label
            {
                Text = error,
                ForeColor = Color.FromArgb(185, 28, 28),
                AutoSize = true,
                MaximumSize = new Size(ContentWidth - 20, 0),
                Margin = new Padding(0, 2, 0, 0),
            });
        }

        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
        if (!allowed)
        {
            buttons.Controls.Add(ActionButton("Allow and connect", () => _manager.AllowAsync(p)));
        }
        else
        {
            if (p.State == PhoneState.Connected)
                buttons.Controls.Add(ActionButton("Disconnect", () => _manager.DisconnectAsync(p)));
            else
            {
                var connect = ActionButton("Connect", () => _manager.ConnectAsync(p));
                connect.Enabled = _manager.ReceiverOn && p.State != PhoneState.Connecting;
                buttons.Controls.Add(connect);
            }
            buttons.Controls.Add(ActionButton("Stop allowing", () => { _manager.Disallow(p); return Task.CompletedTask; }));
        }
        card.Controls.Add(buttons);
        return card;
    }

    private static Button ActionButton(string text, Func<Task> action)
    {
        var button = new Button { Text = text, AutoSize = true, Margin = new Padding(0, 0, 6, 0) };
        button.Click += async (_, _) =>
        {
            button.Enabled = false; // The card is rebuilt afterwards (deferred), so no need to re-enable.
            try { await action(); }
            catch (Exception ex) { Log.Error($"'{text}' failed", ex); }
        };
        return button;
    }

    private void RefreshOutputs()
    {
        if (_outputs.DroppedDown) return; // Don't change the list while the user is choosing.
        var outputs = _audio.GetOutputs();
        var ids = outputs.Select(o => o.Id).ToList();
        var defaultId = _audio.DefaultOutputId;

        _syncing = true;
        if (!ids.SequenceEqual(_outputIds))
        {
            _outputIds = ids;
            _outputs.Items.Clear();
            foreach (var o in outputs) _outputs.Items.Add(o.Name);
        }
        _outputs.SelectedIndex = defaultId is null ? -1 : _outputIds.IndexOf(defaultId);
        _outputs.Enabled = _outputIds.Count > 0;
        _syncing = false;
    }

    private void RefreshVolume()
    {
        if (_volume.Capture) return; // User is dragging the slider.
        var volume = _audio.Volume;
        _syncing = true;
        _volume.Value = volume ?? 0;
        _volume.Enabled = volume is not null;
        _volumeLabel.Text = volume is null ? "No output device" : $"Volume {volume}%";
        _mute.Enabled = volume is not null;
        _mute.Checked = _audio.Muted;
        _syncing = false;
    }

    // ------------------------------------------------------------------ helpers

    private Label Header(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = new Font(Font.FontFamily, 10.5f, FontStyle.Bold),
        Margin = new Padding(0, 16, 0, 6),
    };

    private CheckBox Check(string text, Action<bool> onChange)
    {
        var box = new CheckBox { Text = text, AutoSize = true, Margin = new Padding(0, 2, 0, 2) };
        box.CheckedChanged += (_, _) => { if (!_syncing) onChange(box.Checked); };
        return box;
    }
}

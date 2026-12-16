using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace BtAudioReceiver;

/// <summary>
/// The main window (WPF). Shows status, the volume dial with a live level halo, output devices,
/// paired iPhones and settings. Closing it only hides it; the receiver keeps running in the tray.
/// </summary>
internal partial class MainWindow : Window
{
    private static readonly Color Green = Color.FromRgb(0x22, 0xC5, 0x5E);
    private static readonly Color Blue = Color.FromRgb(0x38, 0xBD, 0xF8);
    private static readonly Color Red = Color.FromRgb(0xF8, 0x71, 0x71);
    private static readonly Color Grey = Color.FromRgb(0x6B, 0x72, 0x80);

    private readonly ConnectionManager _manager;
    private readonly AudioOutput _audio;
    private readonly Settings _settings;
    private readonly Func<string, Task> _switchOutput;
    private readonly Func<(string Text, TrayState State)> _status;
    private readonly Action _exit;
    private readonly DispatcherTimer _frameTimer;
    private readonly DispatcherTimer _slowTimer;

    private List<string> _outputIds = new();
    private bool _syncing;
    private bool _refreshPending;
    private double _level;
    private int _frame;

    public MainWindow(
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

        InitializeComponent();

        // Keyboard input for a WPF window running inside the WinForms message loop.
        System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(this);

        TitleBar.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        MinimizeButton.Click += (_, _) => WindowState = WindowState.Minimized;
        CloseButton.Click += (_, _) => Close();

        // The dial controls only the iPhone's audio (its recording endpoint), never the PC's master volume.
        Dial.ValueChanged += v =>
        {
            _audio.Volume = (int)Math.Round(v * 100);
            if (_audio.Muted && v > 0) _audio.Muted = false; // Turning it up unmutes, like Windows does.
            ShowVolume();
        };
        MuteButton.Click += (_, _) => { _audio.Muted = !_audio.Muted; ShowVolume(); };

        PairButton.Click += (_, _) => TrayApp.OpenUri("ms-settings:bluetooth");
        LogButton.Click += (_, _) => TrayApp.OpenUri(Log.FilePath);
        QuitButton.Click += (_, _) => _exit();
        SettingsToggle.Click += (_, _) =>
        {
            var open = SettingsPanel.Visibility != Visibility.Visible;
            SettingsPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            SettingsChevron.Text = open ? "\uE70E" : "\uE70D";
        };

        // Click (not Checked) fires only for user input, so refreshing the switches doesn't loop back.
        ReceiverSwitch.Click += async (_, _) => await _manager.SetReceiverOnAsync(ReceiverSwitch.IsChecked == true);
        StartupSwitch.Click += (_, _) => StartupRegistration.Set(StartupSwitch.IsChecked == true);
        AutoConnectSwitch.Click += (_, _) => { _settings.AutoConnect = AutoConnectSwitch.IsChecked == true; _settings.Save(); };
        AutoReconnectSwitch.Click += (_, _) => { _settings.AutoReconnect = AutoReconnectSwitch.IsChecked == true; _settings.Save(); };
        ReconnectOnSwitchSwitch.Click += (_, _) =>
        {
            _settings.ReconnectAfterOutputSwitch = ReconnectOnSwitchSwitch.IsChecked == true;
            _settings.Save();
        };
        NotifySwitch.Click += (_, _) => { _settings.ShowNotifications = NotifySwitch.IsChecked == true; _settings.Save(); };

        // ~30 fps for the level halo, once a second for volume / device changes made elsewhere.
        _frameTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        _frameTimer.Tick += (_, _) => AnimateLevel();
        _slowTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _slowTimer.Tick += (_, _) => { RefreshOutputs(); ShowVolume(); };

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                RefreshAll();
                _frameTimer.Start();
                _slowTimer.Start();
            }
            else
            {
                _frameTimer.Stop();
                _slowTimer.Stop();
            }
        };
    }

    /// <summary>Set when the app is really exiting, so closing is not turned into hiding.</summary>
    public bool AllowClose { get; set; }

    /// <summary>Raised when the user closes the window and it goes to the tray.</summary>
    public event Action? HiddenToTray;

    public void ShowAndActivate()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>Coalesced, deferred refresh: safe to call from inside a button's own click handler.</summary>
    public void RequestRefresh()
    {
        if (!IsVisible || _refreshPending) return;
        _refreshPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _refreshPending = false;
            RefreshAll();
        }));
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
            HiddenToTray?.Invoke();
            return;
        }
        _frameTimer.Stop();
        _slowTimer.Stop();
        base.OnClosing(e);
    }

    // ------------------------------------------------------------------ refresh

    private void RefreshAll()
    {
        var (text, state) = _status();
        StatusText.Text = text;
        var color = state switch
        {
            TrayState.Playing => Green,
            TrayState.Ready => Blue,
            TrayState.Problem => Red,
            _ => Grey,
        };
        StatusDot.Fill = new SolidColorBrush(color);
        if (StatusDot.Effect is DropShadowEffect glow) glow.Color = color;
        PulseRing.Stroke = new SolidColorBrush(color);
        PulseRing.Visibility = state == TrayState.Playing ? Visibility.Visible : Visibility.Collapsed;
        SetWindowIcon(state);

        PcNameText.Text = $"Your iPhone sees this PC as \u201C{System.Net.Dns.GetHostName()}\u201D";

        RebuildDevices();
        RefreshOutputs();
        ShowVolume();

        ReceiverSwitch.IsChecked = _manager.ReceiverOn;
        StartupSwitch.IsChecked = StartupRegistration.IsEnabled;
        AutoConnectSwitch.IsChecked = _settings.AutoConnect;
        AutoReconnectSwitch.IsChecked = _settings.AutoReconnect;
        ReconnectOnSwitchSwitch.IsChecked = _settings.ReconnectAfterOutputSwitch;
        NotifySwitch.IsChecked = _settings.ShowNotifications;
    }

    private void SetWindowIcon(TrayState state)
    {
        try
        {
            Icon = Imaging.CreateBitmapSourceFromHIcon(TrayIcons.For(state).Handle, Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
        }
        catch (Exception ex)
        {
            Log.Error("Could not set window icon", ex);
        }
    }

    private void ShowVolume()
    {
        var volume = _audio.Volume;
        var muted = _audio.Muted;
        if (!Dial.IsDragging) Dial.Value = (volume ?? 0) / 100.0;
        Dial.IsEnabled = volume is not null;
        Dial.Muted = muted;
        VolumeNumber.Text = volume is null ? "--" : ((int)Math.Round(Dial.Value * 100)).ToString();
        var connected = _manager.Phones.Any(p => p.State == PhoneState.Connected);
        VolumeCaption.Text = volume is null ? (connected ? "VOLUME N/A" : "NOT CONNECTED") : muted ? "MUTED" : "IPHONE VOLUME";
        MuteButton.Content = muted ? "\uE74F" : "\uE767";
        MuteButton.ToolTip = muted ? "Unmute iPhone" : "Mute iPhone";
        MuteButton.IsEnabled = volume is not null;
    }

    private void AnimateLevel()
    {
        var peak = _audio.Peak;
        _level = Math.Max(peak, _level * 0.86); // Fast attack, smooth release.
        Dial.Level = _level;

        if (++_frame % 15 != 0) return; // Update the caption twice a second.
        var streaming = _manager.Phones.Any(p => p.State == PhoneState.Connected);
        LevelText.Text = (_level > 0.01, streaming) switch
        {
            (true, _) => "Sound from your iPhone is arriving",
            (false, true) => "Connected, but no sound is arriving. Press play on your iPhone",
            _ => " ",
        };
    }

    private void RebuildDevices()
    {
        DevicesPanel.Children.Clear();
        var phones = _manager.Phones
            .OrderByDescending(_manager.IsAllowed)
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        if (phones.Count == 0)
        {
            var empty = Card();
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock { Text = "No paired iPhone yet", FontWeight = FontWeights.SemiBold, FontSize = 14 });
            stack.Children.Add(new TextBlock
            {
                Text = "Click \u201CPair a new iPhone\u201D, pair it in Windows Bluetooth settings, then come back here.",
                Foreground = (Brush)FindResource("SubtleText"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
            });
            empty.Child = stack;
            DevicesPanel.Children.Add(empty);
            return;
        }

        foreach (var phone in phones) DevicesPanel.Children.Add(DeviceCard(phone));
    }

    private Border DeviceCard(Phone p)
    {
        var allowed = _manager.IsAllowed(p);
        var card = Card();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var connected = allowed && p.State == PhoneState.Connected;
        var iconBox = new Border
        {
            Width = 44,
            Height = 44,
            CornerRadius = new CornerRadius(13),
            Background = connected ? (Brush)FindResource("AccentBrush") : new SolidColorBrush(Color.FromRgb(0x24, 0x29, 0x3B)),
            Margin = new Thickness(0, 0, 14, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = "\uE8EA", // Phone
                FontFamily = (FontFamily)FindResource("IconFont"),
                FontSize = 19,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        grid.Children.Add(iconBox);

        var (statusText, statusColor) = !allowed
            ? ("Paired, not allowed to play here yet", Grey)
            : p.State switch
            {
                PhoneState.Connected => ("Connected \u2022 playing through this PC", Green),
                PhoneState.Connecting => ("Connecting\u2026", Blue),
                PhoneState.Ready => ("Ready \u2022 click Connect or pick this PC on the iPhone", Blue),
                _ => ("Off", Grey),
            };

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(new TextBlock { Text = p.Name, FontSize = 15, FontWeight = FontWeights.SemiBold });
        info.Children.Add(new TextBlock
        {
            Text = statusText,
            Foreground = new SolidColorBrush(statusColor),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 0),
        });
        if (p.LastError is { } error)
        {
            info.Children.Add(new TextBlock
            {
                Text = error,
                Foreground = new SolidColorBrush(Red),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Margin = new Thickness(0, 4, 0, 0),
            });
        }
        Grid.SetColumn(info, 1);
        grid.Children.Add(info);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(58, 12, 0, 0) };
        if (!allowed)
        {
            buttons.Children.Add(ActionButton("Allow and connect", "PrimaryButton", () => _manager.AllowAsync(p)));
        }
        else
        {
            if (p.State == PhoneState.Connected)
            {
                buttons.Children.Add(ActionButton("Disconnect", "GhostButton", () => _manager.DisconnectAsync(p)));
            }
            else
            {
                var connect = ActionButton("Connect", "PrimaryButton", () => _manager.ConnectAsync(p));
                connect.IsEnabled = _manager.ReceiverOn && p.State != PhoneState.Connecting;
                buttons.Children.Add(connect);
            }
            buttons.Children.Add(ActionButton("Stop allowing", "LinkButton", () =>
            {
                _manager.Disallow(p);
                return Task.CompletedTask;
            }));
        }
        Grid.SetRow(buttons, 1);
        Grid.SetColumnSpan(buttons, 2);
        grid.Children.Add(buttons);

        card.Child = grid;
        return card;
    }

    private Border Card() => new()
    {
        Background = (Brush)FindResource("CardBrush"),
        BorderBrush = (Brush)FindResource("CardBorderBrush"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(16),
        Padding = new Thickness(16, 14, 16, 14),
        Margin = new Thickness(0, 0, 0, 10),
    };

    private Button ActionButton(string text, string style, Func<Task> action)
    {
        var button = new Button
        {
            Content = text,
            Style = (Style)FindResource(style),
            Margin = new Thickness(0, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false; // The card is rebuilt afterwards, so no need to re-enable.
            try { await action(); }
            catch (Exception ex) { Log.Error($"'{text}' failed", ex); }
            RequestRefresh();
        };
        return button;
    }

    private void RefreshOutputs()
    {
        var outputs = _audio.GetOutputs();
        var ids = outputs.Select(o => o.Id).ToList();
        var defaultId = _audio.DefaultOutputId;

        _syncing = true;
        try
        {
            if (!ids.SequenceEqual(_outputIds))
            {
                _outputIds = ids;
                OutputsPanel.Children.Clear();
                if (outputs.Count == 0)
                {
                    OutputsPanel.Children.Add(new TextBlock
                    {
                        Text = "No speakers or headphones found",
                        Foreground = (Brush)FindResource("SubtleText"),
                    });
                }
                foreach (var output in outputs)
                {
                    var id = output.Id;
                    var chip = new RadioButton
                    {
                        Style = (Style)FindResource("Chip"),
                        GroupName = "Outputs",
                        Tag = id,
                        ToolTip = output.Name,
                        Content = new TextBlock { Text = output.Name, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 340 },
                    };
                    chip.Checked += async (_, _) =>
                    {
                        if (_syncing) return;
                        await _switchOutput(id);
                        RequestRefresh();
                    };
                    OutputsPanel.Children.Add(chip);
                }
            }

            foreach (var chip in OutputsPanel.Children.OfType<RadioButton>())
                chip.IsChecked = (string)chip.Tag == defaultId;
        }
        finally
        {
            _syncing = false;
        }
    }
}

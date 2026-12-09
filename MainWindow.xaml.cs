using System.IO;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace MicaNotch;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _focusTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _collapseTimer = new() { Interval = TimeSpan.FromMilliseconds(650) };
    private readonly DispatcherTimer _noteSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private readonly Stopwatch _focusStopwatch = new();
    private readonly string _settingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MicaNotch", "settings.json");
    private System.Windows.Forms.NotifyIcon? _trayIcon;
    private readonly string _notePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MicaNotch", "note.txt");
    private int _secondsRemaining = 25 * 60;
    private int _selectedMinutes = 25;
    private int _focusStartSeconds;
    private bool _isRunning;
    private bool _isExpanded;
    private bool _isPinned;
    private bool _loadingNote;
    private bool _loadingSettings;
    private bool _noteDirty;
    private MicaSettings _settings = new();

    public MainWindow()
    {
        InitializeComponent();
        LoadSettings();
        ApplyWindowStyle();
        _clockTimer.Tick += (_, _) => UpdateClockAndBattery();
        _focusTimer.Tick += (_, _) => TickFocusTimer();
        _noteSaveTimer.Tick += (_, _) => SaveNoteNow();
        _collapseTimer.Tick += (_, _) =>
        {
            _collapseTimer.Stop();
            if (!_isPinned && !IsMouseOver)
                SetExpanded(false);
        };
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        PositionWindow(GetCollapsedWidth());
        UpdateClockAndBattery();
        LoadNote();
        NoteSaveStatusText.Text = $"Saved on this PC · {NoteInput.Text.Length}/1200 characters";
        UpdateTimerText();
        InitializeTrayIcon();
        _clockTimer.Start();
        if (_settings.StartHiddenToTray)
            Hide();
    }

    private void PositionWindow(double width)
    {
        Width = width;
        Left = Math.Max(0, (SystemParameters.PrimaryScreenWidth - width) / 2);
        Top = 0;
    }

    private void SetExpanded(bool expanded)
    {
        if (_isExpanded == expanded)
            return;

        _isExpanded = expanded;
        _collapseTimer.Stop();
        PinButton.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        CloseButton.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;

        AnimateWindow(expanded);

        if (expanded)
        {
            ExpandedPanel.Visibility = Visibility.Visible;
            Focus();
        }
    }

    private void AnimateWindow(bool expanded)
    {
        var fromWidth = ActualWidth > 0 ? ActualWidth : Width;
        var fromHeight = ActualHeight > 0 ? ActualHeight : Height;
        var fromLeft = Left;
        var fromOpacity = ExpandedPanel.Opacity;

        BeginAnimation(WidthProperty, null);
        BeginAnimation(HeightProperty, null);
        BeginAnimation(LeftProperty, null);
        ExpandedPanel.BeginAnimation(OpacityProperty, null);

        Width = fromWidth;
        Height = fromHeight;
        Left = fromLeft;
        ExpandedPanel.Opacity = fromOpacity;

        var toWidth = expanded ? 520d : GetCollapsedWidth();
        var toHeight = expanded ? 398d : 58d;
        var toLeft = Math.Max(0, (SystemParameters.PrimaryScreenWidth - toWidth) / 2);
        var duration = TimeSpan.FromMilliseconds(_settings.AnimationMilliseconds * (expanded ? 1 : 0.84));
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };

        BeginAnimation(WidthProperty, new DoubleAnimation(fromWidth, toWidth, duration) { EasingFunction = easing });
        BeginAnimation(HeightProperty, new DoubleAnimation(fromHeight, toHeight, duration) { EasingFunction = easing });
        BeginAnimation(LeftProperty, new DoubleAnimation(fromLeft, toLeft, duration) { EasingFunction = easing });

        var targetOpacity = expanded ? 1d : 0d;
        var fadeDuration = TimeSpan.FromMilliseconds(expanded ? 220 : 150);
        var fade = new DoubleAnimation(fromOpacity, targetOpacity, fadeDuration)
        {
            BeginTime = expanded ? TimeSpan.FromMilliseconds(45) : TimeSpan.Zero,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        if (!expanded)
            fade.Completed += (_, _) =>
            {
                if (!_isExpanded)
                    ExpandedPanel.Visibility = Visibility.Collapsed;
            };
        ExpandedPanel.BeginAnimation(OpacityProperty, fade);
    }

    private void Window_MouseEnter(object sender, MouseEventArgs e)
    {
        _collapseTimer.Stop();
        if (_settings.OpenOnHover && !_isExpanded)
            SetExpanded(true);
    }

    private void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_settings.OpenOnHover && _isExpanded && !_isPinned)
            _collapseTimer.Start();
    }

    private void TopBar_Click(object sender, MouseButtonEventArgs e)
    {
        SetExpanded(!_isExpanded);
        e.Handled = true;
    }

    private void Pin_Click(object sender, RoutedEventArgs e)
    {
        _isPinned = !_isPinned;
        PinButton.Foreground = _isPinned ? (System.Windows.Media.Brush)FindResource("AccentBrush") :
            System.Windows.Media.Brushes.White;
        PinButton.ToolTip = _isPinned ? "Unpin" : "Keep open";
        _collapseTimer.Stop();
    }

    private void HideToTray_Click(object sender, RoutedEventArgs e) => Hide();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _isPinned = false;
            SetExpanded(false);
            e.Handled = true;
        }
        else if (e.Key == Key.Q && Keyboard.Modifiers == ModifierKeys.Control)
        {
            Close();
            e.Handled = true;
        }
    }

    private void ShowPanel(Grid panel)
    {
        TodayPanel.Visibility = Visibility.Collapsed;
        FocusPanel.Visibility = Visibility.Collapsed;
        NotesPanel.Visibility = Visibility.Collapsed;
        SettingsPanel.Visibility = Visibility.Collapsed;
        AboutPanel.Visibility = Visibility.Collapsed;
        panel.Visibility = Visibility.Visible;
    }

    private void TodayTab_Click(object sender, RoutedEventArgs e) => ShowPanel(TodayPanel);
    private void FocusTab_Click(object sender, RoutedEventArgs e) => ShowPanel(FocusPanel);
    private void NotesTab_Click(object sender, RoutedEventArgs e) => ShowPanel(NotesPanel);
    private void SettingsTab_Click(object sender, RoutedEventArgs e) => ShowPanel(SettingsPanel);
    private void AboutTab_Click(object sender, RoutedEventArgs e) => ShowPanel(AboutPanel);

    private void WindowStyle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings || sender is not System.Windows.Controls.RadioButton { IsChecked: true })
            return;
        _settings.UseNotchStyle = sender == NotchStyleOption;
        ApplyWindowStyle();
        if (_isExpanded)
            AnimateWindow(true);
        SaveSettings();
    }

    private void BehaviorSetting_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings)
            return;
        _settings.OpenOnHover = OpenOnHoverOption.IsChecked == true;
        _settings.StartHiddenToTray = StartHiddenOption.IsChecked == true;
        if (!_settings.OpenOnHover)
            _collapseTimer.Stop();
        SaveSettings();
    }

    private void AnimationPacing_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSettings || AnimationPacingOption.SelectedItem is not ComboBoxItem { Tag: string tag }
            || !int.TryParse(tag, out var milliseconds))
            return;
        _settings.AnimationMilliseconds = milliseconds;
        SaveSettings();
    }

    private double GetCollapsedWidth() => _settings.UseNotchStyle ? 300d : 270d;

    private void ApplyWindowStyle()
    {
        if (_settings.UseNotchStyle)
        {
            Shell.Margin = new Thickness(0);
            Shell.CornerRadius = new CornerRadius(0, 0, 28, 28);
            Shell.BorderThickness = new Thickness(1, 0, 1, 1);
        }
        else
        {
            Shell.Margin = new Thickness(2);
            Shell.CornerRadius = new CornerRadius(28);
            Shell.BorderThickness = new Thickness(1);
        }
    }

    private void LoadSettings()
    {
        try
        {
            if (File.Exists(_settingsPath))
                _settings = JsonSerializer.Deserialize<MicaSettings>(File.ReadAllText(_settingsPath)) ?? new MicaSettings();
        }
        catch
        {
            _settings = new MicaSettings();
        }

        _settings.AnimationMilliseconds = _settings.AnimationMilliseconds is 220 or 320 or 420
            ? _settings.AnimationMilliseconds
            : 420;
        _loadingSettings = true;
        NotchStyleOption.IsChecked = _settings.UseNotchStyle;
        FloatingStyleOption.IsChecked = !_settings.UseNotchStyle;
        OpenOnHoverOption.IsChecked = _settings.OpenOnHover;
        StartHiddenOption.IsChecked = _settings.StartHiddenToTray;
        AnimationPacingOption.SelectedIndex = _settings.AnimationMilliseconds switch
        {
            420 => 0,
            320 => 1,
            _ => 2
        };
        _loadingSettings = false;
    }

    private void SaveSettings()
    {
        var tempPath = _settingsPath + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            File.WriteAllText(tempPath, JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tempPath, _settingsPath, true);
            SettingsStatusText.Text = "Settings saved on this PC.";
        }
        catch
        {
            SettingsStatusText.Text = "Couldn’t save settings locally.";
        }
    }

    private void QuickFocus_Click(object sender, RoutedEventArgs e)
        => StartQuickFocus();

    private void StartQuickFocus()
    {
        _selectedMinutes = 25;
        _secondsRemaining = 25 * 60;
        _isRunning = true;
        _focusStartSeconds = _secondsRemaining;
        _focusStopwatch.Restart();
        _focusTimer.Start();
        StartPauseButton.Content = "Pause session";
        FocusStatusText.Text = "You’ve got this. One minute at a time.";
        UpdateTimerText();
        ShowPanel(FocusPanel);
    }

    private void InitializeTrayIcon()
    {
        var menu = new System.Windows.Forms.ContextMenuStrip();
        var showItem = new System.Windows.Forms.ToolStripMenuItem("Show Mica Notch");
        showItem.Click += (_, _) => ShowFromTray();
        var focusItem = new System.Windows.Forms.ToolStripMenuItem("Start 25-minute focus");
        focusItem.Click += (_, _) =>
        {
            ShowFromTray();
            StartQuickFocus();
        };
        var exitItem = new System.Windows.Forms.ToolStripMenuItem("Exit");
        exitItem.Click += (_, _) => Close();
        menu.Items.Add(showItem);
        menu.Items.Add(focusItem);
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add(exitItem);

        _trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            Text = "Mica Notch",
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Left)
            {
                if (IsVisible)
                    Hide();
                else
                    ShowFromTray();
            }
        };
    }

    private void ShowFromTray()
    {
        if (!IsVisible)
            Show();
        Activate();
        SetExpanded(true);
    }

    private void Duration_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string tag } || !int.TryParse(tag, out var minutes))
            return;
        _selectedMinutes = minutes;
        _secondsRemaining = minutes * 60;
        _isRunning = false;
        _focusTimer.Stop();
        _focusStopwatch.Reset();
        _focusStartSeconds = _secondsRemaining;
        FocusStatusText.Text = "Take one thing at a time.";
        StartPauseButton.Content = "Start session";
        UpdateTimerText();
    }

    private void StartPause_Click(object sender, RoutedEventArgs e)
    {
        if (!_isRunning && _secondsRemaining == 0)
        {
            _secondsRemaining = _selectedMinutes * 60;
            UpdateTimerText();
        }

        _isRunning = !_isRunning;
        if (_isRunning)
        {
            _focusStartSeconds = _secondsRemaining;
            _focusStopwatch.Restart();
            _focusTimer.Start();
            StartPauseButton.Content = "Pause session";
            FocusStatusText.Text = "You’ve got this. One minute at a time.";
        }
        else
        {
            _secondsRemaining = Math.Max(0, _focusStartSeconds - (int)Math.Ceiling(_focusStopwatch.Elapsed.TotalSeconds));
            _focusStopwatch.Stop();
            _focusTimer.Stop();
            StartPauseButton.Content = "Resume session";
            FocusStatusText.Text = "Paused. Pick it back up when you’re ready.";
        }
    }

    private void ResetTimer_Click(object sender, RoutedEventArgs e)
    {
        _focusTimer.Stop();
        _focusStopwatch.Reset();
        _isRunning = false;
        _secondsRemaining = _selectedMinutes * 60;
        _focusStartSeconds = _secondsRemaining;
        StartPauseButton.Content = "Start session";
        FocusStatusText.Text = "Take one thing at a time.";
        UpdateTimerText();
    }

    private void TickFocusTimer()
    {
        _secondsRemaining = Math.Max(0, _focusStartSeconds - (int)Math.Ceiling(_focusStopwatch.Elapsed.TotalSeconds));
        UpdateTimerText();
        if (_secondsRemaining == 0)
        {
            _focusTimer.Stop();
            _focusStopwatch.Stop();
            _isRunning = false;
            StartPauseButton.Content = "Start again";
            FocusStatusText.Text = "Session complete. Nice work.";
        }
    }

    private void UpdateTimerText() => TimerText.Text =
        $"{_secondsRemaining / 60:00}:{_secondsRemaining % 60:00}";

    private void UpdateClockAndBattery()
    {
        var now = DateTime.Now;
        ClockText.Text = now.ToString("t");
        DateText.Text = now.ToString("ddd, MMM d");
        FullDateText.Text = now.ToString("dddd, MMMM d");
        try
        {
            var power = System.Windows.Forms.SystemInformation.PowerStatus;
            var hasBattery = !power.BatteryChargeStatus.HasFlag(System.Windows.Forms.BatteryChargeStatus.NoSystemBattery);
            var rawPercent = power.BatteryLifePercent;
            int? percent = rawPercent is >= 0 and <= 1 ? (int)Math.Round(rawPercent * 100) : null;
            BatteryText.Text = hasBattery ? (percent is null ? "—" : $"{percent}%") : "AC";
            HomeBatteryText.Text = hasBattery ? (percent is null ? "—" : $"{percent}%") : "AC power";
            PowerStateText.Text = hasBattery
                ? (power.BatteryChargeStatus.HasFlag(System.Windows.Forms.BatteryChargeStatus.Charging)
                    ? "· Charging"
                    : power.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online ? "· Plugged in" : "· On battery")
                : "· Plugged in";
            BatteryProgress.Value = hasBattery ? percent ?? 0 : 100;
        }
        catch
        {
            BatteryText.Text = "—";
            HomeBatteryText.Text = "Unavailable";
            PowerStateText.Text = string.Empty;
            BatteryProgress.Value = 0;
        }
    }

    private void LoadNote()
    {
        try
        {
            if (!File.Exists(_notePath))
                return;
            _loadingNote = true;
            NoteInput.Text = File.ReadAllText(_notePath);
            UpdateReminderPreview();
        }
        catch
        {
            // Notes remain usable in memory if the local profile folder is unavailable.
        }
        finally
        {
            _loadingNote = false;
        }
    }

    private void NoteInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_loadingNote)
        {
            _noteDirty = true;
            NoteSaveStatusText.Text = $"Saving… · {NoteInput.Text.Length}/1200 characters";
            _noteSaveTimer.Stop();
            _noteSaveTimer.Start();
        }
        UpdateReminderPreview();
    }

    private void SaveNoteNow()
    {
        _noteSaveTimer.Stop();
        if (!_noteDirty)
            return;

        var tempPath = _notePath + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_notePath)!);
            File.WriteAllText(tempPath, NoteInput.Text);
            File.Move(tempPath, _notePath, true);
            _noteDirty = false;
            NoteSaveStatusText.Text = $"Saved on this PC · {NoteInput.Text.Length}/1200 characters";
        }
        catch
        {
            NoteSaveStatusText.Text = "Couldn’t save locally · note is still open";
        }
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _clockTimer.Stop();
        _focusTimer.Stop();
        _collapseTimer.Stop();
        _focusStopwatch.Stop();
        SaveNoteNow();
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
    }

    private void UpdateReminderPreview()
    {
        var text = NoteInput?.Text?.Trim() ?? string.Empty;
        ReminderPreview.Text = string.IsNullOrWhiteSpace(text)
            ? "Write a note to keep it close."
            : text.Replace("\r", " ").Replace("\n", " ");
    }

    private sealed class MicaSettings
    {
        public bool UseNotchStyle { get; set; } = true;
        public bool OpenOnHover { get; set; } = true;
        public bool StartHiddenToTray { get; set; }
        public int AnimationMilliseconds { get; set; } = 420;
    }
}


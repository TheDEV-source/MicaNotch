using System.IO;
using System.Diagnostics;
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
    private readonly string _notePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MicaNotch", "note.txt");
    private int _secondsRemaining = 25 * 60;
    private int _selectedMinutes = 25;
    private int _focusStartSeconds;
    private bool _isRunning;
    private bool _isExpanded;
    private bool _isPinned;
    private bool _loadingNote;
    private bool _noteDirty;

    public MainWindow()
    {
        InitializeComponent();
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
        PositionWindow(270);
        UpdateClockAndBattery();
        LoadNote();
        NoteSaveStatusText.Text = $"Saved on this PC · {NoteInput.Text.Length}/1200 characters";
        UpdateTimerText();
        _clockTimer.Start();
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
        PositionWindow(expanded ? 500 : 270);
        PinButton.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        CloseButton.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;

        if (expanded)
        {
            ExpandedPanel.Visibility = Visibility.Visible;
            Height = 58;
            var grow = new DoubleAnimation(58, 398, TimeSpan.FromMilliseconds(260))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { BeginTime = TimeSpan.FromMilliseconds(70) };
            BeginAnimation(HeightProperty, grow);
            ExpandedPanel.BeginAnimation(OpacityProperty, fade);
            Focus();
        }
        else
        {
            var shrink = new DoubleAnimation(398, 58, TimeSpan.FromMilliseconds(190))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(100));
            BeginAnimation(HeightProperty, shrink);
            ExpandedPanel.BeginAnimation(OpacityProperty, fade);
            fade.Completed += (_, _) => ExpandedPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void Window_MouseEnter(object sender, MouseEventArgs e)
    {
        _collapseTimer.Stop();
        if (!_isExpanded)
            SetExpanded(true);
    }

    private void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_isExpanded && !_isPinned)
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

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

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
        AboutPanel.Visibility = Visibility.Collapsed;
        panel.Visibility = Visibility.Visible;
    }

    private void TodayTab_Click(object sender, RoutedEventArgs e) => ShowPanel(TodayPanel);
    private void FocusTab_Click(object sender, RoutedEventArgs e) => ShowPanel(FocusPanel);
    private void NotesTab_Click(object sender, RoutedEventArgs e) => ShowPanel(NotesPanel);
    private void AboutTab_Click(object sender, RoutedEventArgs e) => ShowPanel(AboutPanel);

    private void QuickFocus_Click(object sender, RoutedEventArgs e)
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
    }

    private void UpdateReminderPreview()
    {
        var text = NoteInput?.Text?.Trim() ?? string.Empty;
        ReminderPreview.Text = string.IsNullOrWhiteSpace(text)
            ? "Write a note to keep it close."
            : text.Replace("\r", " ").Replace("\n", " ");
    }
}


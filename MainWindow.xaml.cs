using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Clipboard = System.Windows.Clipboard;
using DataFormats = System.Windows.DataFormats;
using DragDropEffects = System.Windows.DragDropEffects;
using Application = System.Windows.Application;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using Forms = System.Windows.Forms;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using DragEventArgs = System.Windows.DragEventArgs;

namespace MicaNotch;

public partial class MainWindow : Window
{
    private const int WmClipboardUpdate = 0x031D;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _focusTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _collapseTimer = new() { Interval = TimeSpan.FromMilliseconds(650) };
    private readonly DispatcherTimer _noteSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private readonly DispatcherTimer _reminderTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly DispatcherTimer _mediaTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Stopwatch _focusStopwatch = new();
    private readonly string _settingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MicaNotch", "settings.json");
    private readonly string _plannerPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MicaNotch", "planner.json");
    private readonly string _clipboardPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MicaNotch", "clipboard.json");
    private readonly string _alertsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MicaNotch", "alerts.json");
    private readonly string _launchPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MicaNotch", "shortcuts.json");
    private System.Windows.Forms.NotifyIcon? _trayIcon;
    private System.Drawing.Icon? _trayIconImage;
    private readonly string _notePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MicaNotch", "note.txt");
    private int _secondsRemaining = 25 * 60;
    private int _selectedMinutes = 25;
    private int _focusStartSeconds;
    private bool _isRunning;
    private bool _focusSessionPaused;
    private bool _isExpanded;
    private bool _isPinned;
    private bool _loadingNote;
    private bool _loadingSettings = true;
    private bool _noteDirty;
    private bool _initialVisualsStarted;
    private bool _mediaRefreshInProgress;
    private string _mediaArtworkKey = string.Empty;
    private DateTime _lastLowBatteryAlert = DateTime.MinValue;
    private HwndSource? _windowSource;
    private DateTime _plannerMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private DateTime _selectedPlannerDate = DateTime.Today;
    private readonly List<PlannerEntry> _plannerEntries = new();
    private readonly List<ClipboardEntry> _clipboardHistory = new();
    private readonly List<AlertEntry> _alertHistory = new();
    private readonly List<LaunchShortcut> _launchShortcuts = new();
    private readonly HashSet<Guid> _notifiedPlannerEntries = new();
    private MicaSettings _settings = new();

    public MainWindow()
    {
        InitializeComponent();
        LoadSettings();
        ApplyWindowStyle();
        _clockTimer.Tick += (_, _) => UpdateClockAndBattery();
        _focusTimer.Tick += (_, _) => TickFocusTimer();
        _noteSaveTimer.Tick += (_, _) => SaveNoteNow();
        _reminderTimer.Tick += (_, _) => CheckSmartAlerts();
        _mediaTimer.Tick += async (_, _) => await RefreshMediaSessionAsync();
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
        LoadNote();
        NoteSaveStatusText.Text = $"Saved on this PC · {NoteInput.Text.Length}/1200 characters";
        LoadLocalData();
        InitializePlanner();
        InitializeLaunchButtons();
        RefreshClipboardList();
        RefreshAlertsList();
        RefreshDisplayChoice();
        ShowPanel(TodayPanel);
        AboutVersionText.Text = $"Version {GetType().Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? GetType().Assembly.GetName().Version?.ToString(3) ?? "2.1.2"}";
        StartAmbientGlow();
        WeatherCityInput.Text = _settings.WeatherCity;
        if (_settings.WeatherCity.Length > 0)
            WeatherGlanceText.Text = $"Weather for {_settings.WeatherCity} · refresh in Settings";
        UpdateTimerText();
        InitializeTrayIcon();
        UpdateClockAndBattery();
        _clockTimer.Start();
        _reminderTimer.Start();
        _mediaTimer.Start();
        if (_settings.StartHiddenToTray)
            Hide();
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        _windowSource = PresentationSource.FromVisual(this) as HwndSource;
        _windowSource?.AddHook(WindowMessageHook);
        if (_settings.CaptureClipboardText && _windowSource is not null)
            AddClipboardFormatListener(_windowSource.Handle);
    }

    private void PositionWindow(double width)
    {
        var screen = GetTargetDisplay();
        Width = width;
        Left = screen.Bounds.Left + Math.Max(0, (screen.Bounds.Width - width) / 2);
        Top = screen.Bounds.Top;
    }

    private Forms.Screen GetTargetDisplay()
    {
        if (_settings.DisplayDeviceName == "follow-cursor")
            return Forms.Screen.FromPoint(Forms.Cursor.Position);
        if (_settings.DisplayDeviceName.Length > 0 && _settings.DisplayDeviceName != "primary")
        {
            var selected = Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == _settings.DisplayDeviceName);
            if (selected is not null) return selected;
        }
        return Forms.Screen.PrimaryScreen ?? Forms.Screen.AllScreens[0];
    }

    private void MoveToCurrentDisplay()
    {
        if (_settings.DisplayDeviceName != "follow-cursor") return;
        var target = GetTargetDisplay();
        var width = ActualWidth > 0 ? ActualWidth : Width;
        var left = target.Bounds.Left + Math.Max(0, (target.Bounds.Width - width) / 2);
        if (_settings.ReducedMotion)
            Left = left;
        else
            BeginAnimation(LeftProperty, new DoubleAnimation(Left, left, TimeSpan.FromMilliseconds(240))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        Top = target.Bounds.Top;
        DisplayNameText.Text = target.Primary ? "Primary display" : target.DeviceName;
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
        var contentMotion = ExpandedPanel.RenderTransform as TransformGroup;
        if (contentMotion is null)
        {
            contentMotion = new TransformGroup();
            contentMotion.Children.Add(new ScaleTransform(0.985, 0.985));
            contentMotion.Children.Add(new TranslateTransform(0, 12));
            ExpandedPanel.RenderTransform = contentMotion;
        ExpandedPanel.RenderTransformOrigin = new System.Windows.Point(0.5, 0);
        }
        var contentScale = contentMotion.Children.OfType<ScaleTransform>().First();
        var contentTranslation = contentMotion.Children.OfType<TranslateTransform>().First();
        var fromContentY = contentTranslation.Y;
        var fromScale = contentScale.ScaleX;

        BeginAnimation(WidthProperty, null);
        BeginAnimation(HeightProperty, null);
        BeginAnimation(LeftProperty, null);
        ExpandedPanel.BeginAnimation(OpacityProperty, null);
        contentTranslation.BeginAnimation(TranslateTransform.YProperty, null);
        contentScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        contentScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);

        Width = fromWidth;
        Height = fromHeight;
        Left = fromLeft;
        ExpandedPanel.Opacity = fromOpacity;
        contentTranslation.Y = fromContentY;

        var toWidth = expanded ? 720d : GetCollapsedWidth();
        var toHeight = expanded ? 600d : 64d;
        var screen = GetTargetDisplay();
        var toLeft = screen.Bounds.Left + Math.Max(0, (screen.Bounds.Width - toWidth) / 2);
        // Scale duration to the remaining travel so reversing mid-animation stays responsive.
        var travel = Math.Max(
            Math.Abs(toWidth - fromWidth) / 420d,
            Math.Abs(toHeight - fromHeight) / 536d);
        var duration = TimeSpan.FromMilliseconds(_settings.AnimationMilliseconds * Math.Clamp(travel, 0.32, 1));
        if (_settings.ReducedMotion)
        {
            BeginAnimation(WidthProperty, null);
            BeginAnimation(HeightProperty, null);
            BeginAnimation(LeftProperty, null);
            ExpandedPanel.BeginAnimation(OpacityProperty, null);
            contentTranslation.BeginAnimation(TranslateTransform.YProperty, null);
            contentScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            contentScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            Width = toWidth;
            Height = toHeight;
            Left = toLeft;
            ExpandedPanel.Opacity = expanded ? 1 : 0;
            contentTranslation.Y = 0;
            contentScale.ScaleX = contentScale.ScaleY = 1;
            if (!expanded) ExpandedPanel.Visibility = Visibility.Collapsed;
            return;
        }
        var easing = new CubicEase { EasingMode = EasingMode.EaseInOut };

        BeginAnimation(WidthProperty, new DoubleAnimation(fromWidth, toWidth, duration) { EasingFunction = easing });
        BeginAnimation(HeightProperty, new DoubleAnimation(fromHeight, toHeight, duration) { EasingFunction = easing });
        BeginAnimation(LeftProperty, new DoubleAnimation(fromLeft, toLeft, duration) { EasingFunction = easing });

        var targetOpacity = expanded ? 1d : 0d;
        var fade = new DoubleAnimation(fromOpacity, targetOpacity, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        var contentY = expanded ? 0d : 12d;
        contentTranslation.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(fromContentY, contentY, duration)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            });
        var scaleTarget = expanded ? 1d : 0.985d;
        var scaleAnimation = new DoubleAnimation(fromScale, scaleTarget, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        contentScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnimation);
        contentScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnimation.Clone());
        if (!expanded)
            fade.Completed += (_, _) =>
            {
                if (!_isExpanded)
                    ExpandedPanel.Visibility = Visibility.Collapsed;
            };
        if (expanded)
            fade.BeginTime = TimeSpan.FromMilliseconds(55);
        ExpandedPanel.BeginAnimation(OpacityProperty, fade);
    }

    private void StartAmbientGlow()
    {
        if (_initialVisualsStarted) return;
        _initialVisualsStarted = true;
        if (_settings.ReducedMotion)
        {
            AccentIndicator.Opacity = 1;
            return;
        }
        var pulse = new DoubleAnimation(0.86, 1, TimeSpan.FromSeconds(2.6))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        AccentIndicator.BeginAnimation(UIElement.OpacityProperty, pulse);
    }

    private void Window_MouseEnter(object sender, MouseEventArgs e)
    {
        _collapseTimer.Stop();
        if (_settings.DisplayDeviceName == "follow-cursor")
            MoveToCurrentDisplay();
        if (_settings.OpenOnHover && !_isExpanded)
            SetExpanded(true);
    }

    private void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_settings.OpenOnHover && _isExpanded && !_isPinned)
            _collapseTimer.Start();
        if (_settings.DisplayDeviceName == "follow-cursor")
            MoveToCurrentDisplay();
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
        else if (Keyboard.Modifiers == ModifierKeys.Alt)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var panel = key switch
            {
                Key.M => MediaPanel,
                Key.P => PlannerPanel,
                Key.F => FocusPanel,
                Key.N => NotesPanel,
                Key.T => TodayPanel,
                _ => null
            };
            if (panel is not null)
            {
                SetExpanded(true);
                ShowPanel(panel);
                e.Handled = true;
            }
        }
    }

    private void ShowPanel(Grid panel)
    {
        var shouldAnimate = panel.Visibility != Visibility.Visible;
        TodayPanel.Visibility = Visibility.Collapsed;
        MediaPanel.Visibility = Visibility.Collapsed;
        PlannerPanel.Visibility = Visibility.Collapsed;
        FocusPanel.Visibility = Visibility.Collapsed;
        ControlsPanel.Visibility = Visibility.Collapsed;
        ClipboardPanel.Visibility = Visibility.Collapsed;
        LaunchPanel.Visibility = Visibility.Collapsed;
        AlertsPanel.Visibility = Visibility.Collapsed;
        NotesPanel.Visibility = Visibility.Collapsed;
        SettingsPanel.Visibility = Visibility.Collapsed;
        AboutPanel.Visibility = Visibility.Collapsed;
        if (shouldAnimate)
        {
            panel.BeginAnimation(OpacityProperty, null);
            panel.Opacity = 0;
            var transition = panel.RenderTransform as TranslateTransform ?? new TranslateTransform();
            panel.RenderTransform = transition;
            transition.BeginAnimation(TranslateTransform.YProperty, null);
            transition.Y = 8;
            panel.RenderTransformOrigin = new System.Windows.Point(0, 0);
        }
        panel.Visibility = Visibility.Visible;
        if (shouldAnimate)
        {
            var transitionTime = TimeSpan.FromMilliseconds(Math.Clamp(_settings.AnimationMilliseconds * 0.34, 130, 210));
            panel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, transitionTime)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
            ((TranslateTransform)panel.RenderTransform).BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(8, 0, transitionTime)
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
        }
        Button? selectedButton = panel == AboutPanel ? SettingsNavButton : panel switch
        {
            var p when p == TodayPanel => TodayNavButton,
            var p when p == MediaPanel => MediaNavButton,
            var p when p == PlannerPanel => PlannerNavButton,
            var p when p == FocusPanel => FocusNavButton,
            var p when p == NotesPanel => NotesNavButton,
            var p when p == ControlsPanel => ControlsNavButton,
            var p when p == ClipboardPanel => ClipboardNavButton,
            var p when p == LaunchPanel => LaunchNavButton,
            var p when p == AlertsPanel => AlertsNavButton,
            var p when p == SettingsPanel => SettingsNavButton,
            _ => null
        };
        var accent = (Color)Application.Current.Resources["Accent"];
        foreach (var button in new[] { TodayNavButton, MediaNavButton, PlannerNavButton, FocusNavButton,
                     NotesNavButton, ControlsNavButton, ClipboardNavButton, LaunchNavButton, AlertsNavButton, SettingsNavButton })
        {
            button.Foreground = (Brush)FindResource("MutedBrush");
            button.Background = Brushes.Transparent;
            button.FontWeight = FontWeights.Normal;
        }
        if (selectedButton is not null)
        {
            selectedButton.Foreground = (Brush)FindResource("AccentBrush");
            selectedButton.Background = new SolidColorBrush(Color.FromArgb(35, accent.R, accent.G, accent.B));
            selectedButton.FontWeight = FontWeights.SemiBold;
        }
    }

    private Grid? GetModePanel(string name) => name switch
    {
        "Today" => TodayPanel, "Media" => MediaPanel, "Planner" => PlannerPanel,
        "Focus" => FocusPanel, "Notes" => NotesPanel, "Controls" => ControlsPanel,
        "Clipboard" => ClipboardPanel, "Launch" => LaunchPanel, "Alerts" => AlertsPanel,
        "Settings" => SettingsPanel, _ => null
    };

    private void TodayTab_Click(object sender, RoutedEventArgs e) => ShowPanel(TodayPanel);
    private void MediaTab_Click(object sender, RoutedEventArgs e) => ShowPanel(MediaPanel);
    private void PlannerTab_Click(object sender, RoutedEventArgs e)
    {
        InitializePlanner();
        ShowPanel(PlannerPanel);
    }
    private void FocusTab_Click(object sender, RoutedEventArgs e) => ShowPanel(FocusPanel);
    private void NotesTab_Click(object sender, RoutedEventArgs e) => ShowPanel(NotesPanel);
    private void ControlsTab_Click(object sender, RoutedEventArgs e) => ShowPanel(ControlsPanel);
    private void ClipboardTab_Click(object sender, RoutedEventArgs e) => ShowPanel(ClipboardPanel);
    private void LaunchTab_Click(object sender, RoutedEventArgs e) => ShowPanel(LaunchPanel);
    private void AlertsTab_Click(object sender, RoutedEventArgs e) => ShowPanel(AlertsPanel);
    private void SettingsTab_Click(object sender, RoutedEventArgs e) => ShowPanel(SettingsPanel);
    private void AboutTab_Click(object sender, RoutedEventArgs e) => ShowPanel(AboutPanel);

    private void TopBar_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_isExpanded)
            return;
        var modes = _settings.ModeOrder
            .Where(name => !_settings.HiddenModes.Contains(name))
            .Select(GetModePanel)
            .Where(panel => panel is not null)
            .Cast<Grid>()
            .ToArray();
        if (modes.Length < 2) return;
        var current = Array.FindIndex(modes, p => p.Visibility == Visibility.Visible);
        if (current < 0) current = 0;
        var next = (current + (e.Delta < 0 ? 1 : modes.Length - 1)) % modes.Length;
        ShowPanel(modes[next]);
        e.Handled = true;
    }

    private void LoadLocalData()
    {
        _plannerEntries.Clear();
        _plannerEntries.AddRange(ReadJson(_plannerPath, new List<PlannerEntry>()));
        _clipboardHistory.Clear();
        if (_settings.CaptureClipboardText)
            _clipboardHistory.AddRange(ReadJson(_clipboardPath, new List<ClipboardEntry>()));
        _alertHistory.Clear();
        _alertHistory.AddRange(ReadJson(_alertsPath, new List<AlertEntry>()));
        _launchShortcuts.Clear();
        _launchShortcuts.AddRange(ReadJson(_launchPath, new List<LaunchShortcut>()));
    }

    private static T ReadJson<T>(string path, T fallback)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) ?? fallback : fallback; }
        catch { return fallback; }
    }

    private static void WriteJson<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, path, true);
        }
        catch { }
    }

    private void InitializePlanner()
    {
        if (_plannerEntries.Count == 0)
            _selectedPlannerDate = DateTime.Today;
        PlannerDueDatePicker.SelectedDate ??= _selectedPlannerDate;
        RefreshPlanner();
    }

    private void RefreshPlanner()
    {
        if (PlannerMonthText is null) return;
        PlannerMonthText.Text = _plannerMonth.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
        CalendarDaysGrid.Children.Clear();
        var offset = ((int)_plannerMonth.DayOfWeek + 6) % 7;
        var firstCell = _plannerMonth.AddDays(-offset);
        for (var i = 0; i < 42; i++)
        {
            var date = firstCell.AddDays(i);
            var dayEntries = _plannerEntries.Count(t => t.DueAt?.Date == date.Date && !t.IsComplete);
            var button = new Button
            {
                Content = dayEntries > 0 ? $"{date.Day} ·" : date.Day.ToString(CultureInfo.InvariantCulture),
                Style = (Style)FindResource("TabButton"),
                Padding = new Thickness(2, 4, 2, 4),
                FontSize = 11,
                Opacity = date.Month == _plannerMonth.Month ? 1 : 0.35,
                Background = date.Date == _selectedPlannerDate.Date ? (Brush)FindResource("AccentBrush") : Brushes.Transparent,
                ToolTip = dayEntries == 0 ? date.ToString("D") : $"{date:D} · {dayEntries} item(s)"
            };
            button.Click += (_, _) =>
            {
                _selectedPlannerDate = date.Date;
                PlannerDueDatePicker.SelectedDate = _selectedPlannerDate;
                RefreshPlanner();
            };
            CalendarDaysGrid.Children.Add(button);
        }

        SelectedDateText.Text = _selectedPlannerDate.ToString("dddd, MMMM d", CultureInfo.CurrentCulture);
        PlannerDayHeadingText.Text = _selectedPlannerDate.Date == DateTime.Today
            ? "Today's plans"
            : $"Plans for {_selectedPlannerDate:MMM d}";
        PlannerItemsPanel.Items.Clear();
        var dayItems = _plannerEntries.Where(t => t.DueAt?.Date == _selectedPlannerDate.Date)
            .OrderBy(t => t.DueAt).ThenBy(t => t.Title).ToList();
        if (dayItems.Count == 0)
        {
            PlannerItemsPanel.Items.Add(new TextBlock { Text = "Nothing planned for this day.", Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(2, 8, 0, 0) });
        }
        foreach (var entry in dayItems)
        {
            var row = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 3, 0, 3) };
            var remove = new Button { Content = "×", Style = (Style)FindResource("TabButton"), Tag = entry.Id, Padding = new Thickness(8, 4, 8, 4) };
            remove.Click += (_, _) => { _plannerEntries.RemoveAll(t => t.Id == entry.Id); SavePlanner(); RefreshPlanner(); };
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            if (!string.IsNullOrWhiteSpace(entry.Link))
            {
                var open = new Button { Content = "↗", Style = (Style)FindResource("TabButton"), Tag = entry.Link, Padding = new Thickness(8, 4, 8, 4), ToolTip = "Open captured item" };
                open.Click += (_, _) => OpenShortcut(entry.Link, entry.Title);
                DockPanel.SetDock(open, Dock.Right);
                row.Children.Add(open);
            }
            var check = new CheckBox
            {
                Content = $"{entry.DueAt: h:mm tt}  {entry.Title}",
                IsChecked = entry.IsComplete,
                Foreground = (Brush)FindResource("TextBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = entry.Title
            };
            check.Checked += (_, _) => { entry.IsComplete = true; SavePlanner(); RefreshPlanner(); };
            check.Unchecked += (_, _) => { entry.IsComplete = false; entry.Notified = false; SavePlanner(); RefreshPlanner(); };
            row.Children.Add(check);
            PlannerItemsPanel.Items.Add(new Border { Background = (Brush)FindResource("PanelBrush"), CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 5, 6, 5), Child = row });
        }
        UpdateNextPlannerItem();
    }

    private void SavePlanner() => WriteJson(_plannerPath, _plannerEntries);

    private void UpdateNextPlannerItem()
    {
        var next = _plannerEntries.Where(t => !t.IsComplete && t.DueAt >= DateTime.Today)
            .OrderBy(t => t.DueAt).FirstOrDefault();
        NextPlannerItemText.Text = next is null ? "No upcoming tasks yet."
            : $"Next: {next.Title} · {next.DueAt:ddd h:mm tt}";
    }

    private void PreviousMonth_Click(object sender, RoutedEventArgs e)
    {
        _plannerMonth = _plannerMonth.AddMonths(-1);
        RefreshPlanner();
    }

    private void NextMonth_Click(object sender, RoutedEventArgs e)
    {
        _plannerMonth = _plannerMonth.AddMonths(1);
        RefreshPlanner();
    }

    private void AddPlannerItem_Click(object sender, RoutedEventArgs e)
    {
        var title = PlannerTitleInput.Text.Trim();
        if (title.Length == 0)
        {
            PlannerStatusText.Text = "Add a title for this task or event first.";
            PlannerTitleInput.Focus();
            return;
        }
        var date = (PlannerDueDatePicker.SelectedDate ?? _selectedPlannerDate).Date;
        var time = TimeSpan.FromHours(9);
        if (!string.IsNullOrWhiteSpace(PlannerDueTimeInput.Text))
        {
            if (!DateTime.TryParse(PlannerDueTimeInput.Text, CultureInfo.CurrentCulture, DateTimeStyles.None, out var parsed))
            {
                PlannerStatusText.Text = "Time not recognized. Try 3:30 PM, or leave it blank.";
                return;
            }
            time = parsed.TimeOfDay;
        }
        _plannerEntries.Add(new PlannerEntry { Id = Guid.NewGuid(), Title = title, DueAt = date + time, NotifyWhenDue = true });
        _plannerMonth = new DateTime(date.Year, date.Month, 1);
        _selectedPlannerDate = date;
        PlannerTitleInput.Clear();
        PlannerDueTimeInput.Clear();
        PlannerStatusText.Text = "Saved on this PC.";
        PlannerTitleInput.Focus();
        SavePlanner();
        RefreshPlanner();
        AddAlert("Added to planner", title);
    }

    private void PlannerInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        AddPlannerItem_Click(sender, e);
        e.Handled = true;
    }

    private void LaunchPathInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        AddLaunchShortcut_Click(sender, e);
        e.Handled = true;
    }

    private void ImportCalendar_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Calendar files (*.ics)|*.ics|All files (*.*)|*.*", Title = "Import a calendar file" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var summary = "Imported event";
            DateTime? due = null;
            var added = 0;
            var inEvent = false;
            foreach (var line in UnfoldCalendarLines(File.ReadLines(dialog.FileName)))
            {
                if (line.Equals("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    inEvent = true;
                    summary = "Imported event";
                    due = null;
                    continue;
                }
                if (!inEvent) continue;
                if (line.StartsWith("SUMMARY:", StringComparison.OrdinalIgnoreCase))
                    summary = UnescapeCalendarText(line[8..]);
                else if (line.StartsWith("DTSTART", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryParseCalendarStart(line, out var parsed)) due = parsed;
                }
                else if (line.Equals("END:VEVENT", StringComparison.OrdinalIgnoreCase))
                {
                    if (due.HasValue)
                    {
                        _plannerEntries.Add(new PlannerEntry { Id = Guid.NewGuid(), Title = summary, DueAt = due.Value, NotifyWhenDue = true });
                        added++;
                    }
                    inEvent = false;
                }
            }
            SavePlanner();
            RefreshPlanner();
            PlannerStatusText.Text = $"Imported {added} event(s).";
            AddAlert("Calendar imported", $"Added {added} event(s) from the selected file.");
        }
        catch (Exception ex)
        {
            PlannerStatusText.Text = "Calendar import failed. Check that the file is a valid .ics calendar.";
            AddAlert("Calendar import failed", ex.Message);
        }
    }

    private static IEnumerable<string> UnfoldCalendarLines(IEnumerable<string> lines)
    {
        string? pending = null;
        foreach (var rawLine in lines)
        {
            if (rawLine.Length > 0 && (rawLine[0] == ' ' || rawLine[0] == '\t'))
            {
                pending = (pending ?? string.Empty) + rawLine[1..];
                continue;
            }
            if (pending is not null) yield return pending;
            pending = rawLine.TrimEnd('\r');
        }
        if (pending is not null) yield return pending;
    }

    private static string UnescapeCalendarText(string value) => value
        .Replace("\\n", " ", StringComparison.OrdinalIgnoreCase)
        .Replace("\\,", ",", StringComparison.Ordinal)
        .Replace("\\;", ";", StringComparison.Ordinal)
        .Replace("\\\\", "\\", StringComparison.Ordinal);

    private static bool TryParseCalendarStart(string line, out DateTime localDateTime)
    {
        localDateTime = default;
        var separator = line.IndexOf(':');
        if (separator < 0) return false;
        var property = line[..separator].Split(';');
        var value = line[(separator + 1)..].Trim();
        var dateFormats = new[] { "yyyyMMdd'T'HHmmss'Z'", "yyyyMMdd'T'HHmmss", "yyyyMMdd'T'HHmm", "yyyyMMdd" };
        if (!DateTime.TryParseExact(value, dateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            return false;

        // DATE values and floating local times must not be shifted as if they were UTC.
        if (value.Length == 8)
        {
            localDateTime = DateTime.SpecifyKind(parsed.Date, DateTimeKind.Local);
            return true;
        }
        if (value.EndsWith('Z'))
        {
            localDateTime = DateTime.SpecifyKind(parsed, DateTimeKind.Utc).ToLocalTime();
            return true;
        }

        var tzid = property.Skip(1).FirstOrDefault(part => part.StartsWith("TZID=", StringComparison.OrdinalIgnoreCase))?[5..].Trim('"');
        if (!string.IsNullOrWhiteSpace(tzid))
        {
            try
            {
                var zone = TimeZoneInfo.FindSystemTimeZoneById(tzid);
                localDateTime = TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(parsed, DateTimeKind.Unspecified), zone, TimeZoneInfo.Local);
                return true;
            }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
            catch (ArgumentException) { }
        }
        localDateTime = DateTime.SpecifyKind(parsed, DateTimeKind.Local);
        return true;
    }

    private void CheckSmartAlerts()
    {
        var now = DateTime.Now;
        foreach (var entry in _plannerEntries.Where(t => !t.IsComplete && t.NotifyWhenDue && string.IsNullOrWhiteSpace(t.Link)
                     && !t.Notified && t.DueAt.HasValue && t.DueAt.Value <= now))
        {
            entry.Notified = true;
            AddAlert("Task due", entry.Title);
        }
        SavePlanner();
    }

    private void AddAlert(string title, string message)
    {
        _alertHistory.Insert(0, new AlertEntry { Title = title, Message = message, Time = DateTime.Now });
        if (_alertHistory.Count > 30) _alertHistory.RemoveRange(30, _alertHistory.Count - 30);
        WriteJson(_alertsPath, _alertHistory);
        RefreshAlertsList();
        if (!IsQuietHours() && _trayIcon is not null)
        {
            var text = _settings.ShowNotificationContents ? message : "Open Mica Notch to view details.";
            _trayIcon.ShowBalloonTip(3500, title, text, Forms.ToolTipIcon.Info);
        }
    }

    private bool IsQuietHours()
    {
        if (!_settings.QuietHours) return false;
        var time = DateTime.Now.TimeOfDay;
        return time >= TimeSpan.FromHours(22) || time < TimeSpan.FromHours(7);
    }

    private void RefreshAlertsList()
    {
        if (AlertsItemsPanel is null) return;
        AlertsItemsPanel.Items.Clear();
        foreach (var item in _alertHistory)
        {
            var details = new StackPanel();
            details.Children.Add(new TextBlock { Text = item.Title, Foreground = (Brush)FindResource("TextBrush"), FontWeight = FontWeights.SemiBold });
            details.Children.Add(new TextBlock { Text = _settings.ShowNotificationContents ? item.Message : "Details hidden by settings.", Foreground = (Brush)FindResource("MutedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            details.Children.Add(new TextBlock { Text = item.Time.ToString("t"), Foreground = (Brush)FindResource("MutedBrush"), FontSize = 10, Margin = new Thickness(0, 4, 0, 0) });
            AlertsItemsPanel.Items.Add(new Border { Background = (Brush)FindResource("PanelBrush"), CornerRadius = new CornerRadius(12), Padding = new Thickness(12), Margin = new Thickness(0, 2, 0, 6), Child = details });
        }
        if (_alertHistory.Count == 0)
            AlertsItemsPanel.Items.Add(new TextBlock { Text = "No alerts yet. Timer and due-task alerts appear here.", Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(3, 8, 0, 0) });
    }

    private void ClearAlerts_Click(object sender, RoutedEventArgs e)
    {
        _alertHistory.Clear();
        WriteJson(_alertsPath, _alertHistory);
        RefreshAlertsList();
    }

    private void RefreshClipboardList()
    {
        if (ClipboardItemsPanel is null) return;
        ClipboardItemsPanel.Items.Clear();
        var query = ClipboardSearchInput?.Text?.Trim() ?? string.Empty;
        var visibleHistory = _settings.CaptureClipboardText ? _clipboardHistory : Enumerable.Empty<ClipboardEntry>();
        var matchingEntries = visibleHistory.OrderByDescending(c => c.Pinned).ThenByDescending(c => c.CopiedAt)
            .Where(entry => entry.Text.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        foreach (var item in matchingEntries)
        {
            var row = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 3, 0, 3) };
            var copy = new Button { Content = "Copy", Style = (Style)FindResource("IslandButton"), Tag = item.Text, Padding = new Thickness(10, 5, 10, 5) };
            copy.Click += (_, _) =>
            {
                try { Clipboard.SetText(item.Text); ClipboardStatusText.Text = "Copied to clipboard."; }
                catch { ClipboardStatusText.Text = "Couldn’t access the clipboard. Try again."; }
            };
            DockPanel.SetDock(copy, Dock.Right);
            row.Children.Add(copy);
            var pin = new Button { Content = item.Pinned ? "Pinned" : "Pin", Style = (Style)FindResource("TabButton"), Tag = item, Padding = new Thickness(8, 4, 8, 4) };
            pin.Click += (_, _) => { item.Pinned = !item.Pinned; WriteJson(_clipboardPath, _clipboardHistory); RefreshClipboardList(); };
            DockPanel.SetDock(pin, Dock.Right);
            row.Children.Add(pin);
            row.Children.Add(new TextBlock { Text = item.Text.Replace("\r", " ").Replace("\n", " "), Foreground = (Brush)FindResource("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = item.Text, Margin = new Thickness(5) });
            ClipboardItemsPanel.Items.Add(new Border { Background = (Brush)FindResource("PanelBrush"), CornerRadius = new CornerRadius(10), Padding = new Thickness(7), Child = row });
        }
        if (matchingEntries.Length == 0)
        {
            var emptyMessage = !_settings.CaptureClipboardText ? "Turn on clipboard capture in Settings to save copied text."
                : _clipboardHistory.Count == 0 ? "No copied text saved yet. Copy something to add it here."
                : "No saved text matches this search.";
            ClipboardItemsPanel.Items.Add(new TextBlock { Text = emptyMessage, Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(3, 8, 0, 0), TextWrapping = TextWrapping.Wrap });
        }
        ClipboardStatusText.Text = _settings.CaptureClipboardText ? $"Local history · {_clipboardHistory.Count} item(s)" : "Clipboard capture is off.";
    }

    private void ClipboardSearch_TextChanged(object sender, TextChangedEventArgs e) => RefreshClipboardList();

    private void CaptureClipboardText()
    {
        if (!_settings.CaptureClipboardText) return;
        try
        {
            if (!Clipboard.ContainsText()) return;
            var value = Clipboard.GetText().Trim();
            if (value.Length == 0 || value.Length > 1200) return;
            var pinned = _clipboardHistory.FirstOrDefault(c => c.Text == value)?.Pinned ?? false;
            _clipboardHistory.RemoveAll(c => c.Text == value);
            _clipboardHistory.Insert(0, new ClipboardEntry { Text = value, Pinned = pinned, CopiedAt = DateTime.Now });
            while (_clipboardHistory.Count > 30)
            {
                var lastUnpinned = _clipboardHistory.FindLastIndex(c => !c.Pinned);
                if (lastUnpinned < 0) break;
                _clipboardHistory.RemoveAt(lastUnpinned);
            }
            WriteJson(_clipboardPath, _clipboardHistory);
            RefreshClipboardList();
        }
        catch { }
    }

    private void ClearClipboard_Click(object sender, RoutedEventArgs e)
    {
        _clipboardHistory.Clear();
        WriteJson(_clipboardPath, new List<ClipboardEntry>());
        RefreshClipboardList();
    }

    private IntPtr WindowMessageHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmClipboardUpdate && _settings.CaptureClipboardText)
            Dispatcher.BeginInvoke(CaptureClipboardText);
        return IntPtr.Zero;
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText) || e.Data.GetDataPresent(DataFormats.Text)
            ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        var captured = 0;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            foreach (var file in files.Take(10))
            {
                try
                {
                    var info = new FileInfo(file);
                    _plannerEntries.Add(new PlannerEntry { Id = Guid.NewGuid(), Title = $"Review {info.Name}", DueAt = DateTime.Now, Link = file, NotifyWhenDue = false });
                    captured++;
                }
                catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException) { }
            }
            SavePlanner();
            RefreshPlanner();
        }
        else if ((e.Data.GetData(DataFormats.UnicodeText) as string ?? e.Data.GetData(DataFormats.Text) as string) is string text)
        {
            text = text.Trim();
            if (text.Length > 0)
            {
                var title = text.Replace("\r", " ").Replace("\n", " ");
                if (title.Length > 100) title = title[..100] + "…";
                var isLink = text.StartsWith("http", StringComparison.OrdinalIgnoreCase);
                _plannerEntries.Add(new PlannerEntry { Id = Guid.NewGuid(), Title = title, DueAt = DateTime.Now, Link = isLink ? text : null, NotifyWhenDue = false });
                SavePlanner();
                RefreshPlanner();
                captured++;
            }
        }
        if (captured > 0)
        {
            DropCaptureStatusText.Text = $"Captured {captured} item(s) to Planner.";
            AddAlert("Captured to Planner", $"Added {captured} item(s) from a drop.");
        }
        e.Handled = true;
    }

    private void WindowStyle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings || sender is not System.Windows.Controls.RadioButton { IsChecked: true })
            return;
        _settings.UseNotchStyle = sender == NotchStyleOption;
        ApplyWindowStyle();
        AnimateWindow(_isExpanded);
        SaveSettings();
    }

    private void BehaviorSetting_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings)
            return;
        _settings.OpenOnHover = OpenOnHoverOption.IsChecked == true;
        _settings.StartHiddenToTray = StartHiddenOption.IsChecked == true;
        _settings.LaunchAtStartup = LaunchAtStartupOption.IsChecked == true;
        _settings.ShowNotificationContents = ShowNotificationContentsOption.IsChecked == true;
        _settings.QuietHours = QuietHoursOption.IsChecked == true;
        _settings.ReducedMotion = ReducedMotionOption.IsChecked == true;
        _initialVisualsStarted = false;
        StartAmbientGlow();
        var wasCapturingClipboard = _settings.CaptureClipboardText;
        _settings.CaptureClipboardText = CaptureClipboardOption.IsChecked == true;
        if (!_settings.OpenOnHover)
            _collapseTimer.Stop();
        UpdateClipboardCapture(wasCapturingClipboard, _settings.CaptureClipboardText);
        SetLaunchAtStartup(_settings.LaunchAtStartup);
        RefreshAlertsList();
        SaveSettings();
    }

    private void BetaMode_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings) return;
        _settings.BetaMode = BetaModeOption.IsChecked == true;
        GlanceText.Visibility = _settings.BetaMode ? Visibility.Visible : Visibility.Collapsed;
        UpdateGlance();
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

    private void Accent_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSettings || AccentOption.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        _settings.AccentName = tag;
        ApplyAccent();
        var visiblePanel = new[] { TodayPanel, MediaPanel, PlannerPanel, FocusPanel, NotesPanel,
            ControlsPanel, ClipboardPanel, LaunchPanel, AlertsPanel, SettingsPanel, AboutPanel }
            .FirstOrDefault(panel => panel.Visibility == Visibility.Visible);
        if (visiblePanel is not null) ShowPanel(visiblePanel);
        SaveSettings();
    }

    private void Display_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSettings || DisplayOption.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        _settings.DisplayDeviceName = tag;
        var screen = GetTargetDisplay();
        PositionWindow(_isExpanded ? 720 : GetCollapsedWidth());
        DisplayNameText.Text = tag == "follow-cursor" ? "Follow cursor display" : (screen.Primary ? "Primary display" : screen.DeviceName);
        SaveSettings();
    }

    private void RefreshDisplayChoice()
    {
        _loadingSettings = true;
        DisplayOption.Items.Clear();
        DisplayOption.Items.Add(new ComboBoxItem { Content = "Follow cursor", Tag = "follow-cursor" });
        foreach (var screen in Forms.Screen.AllScreens)
            DisplayOption.Items.Add(new ComboBoxItem { Content = screen.Primary ? "Primary display" : screen.DeviceName, Tag = screen.Primary ? "primary" : screen.DeviceName });
        var choice = DisplayOption.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == _settings.DisplayDeviceName)
            ?? DisplayOption.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == "primary");
        DisplayOption.SelectedItem = choice;
        _loadingSettings = false;
        var target = GetTargetDisplay();
        DisplayNameText.Text = _settings.DisplayDeviceName == "follow-cursor" ? "Follow cursor display" : target.Primary ? "Primary display" : target.DeviceName;
    }

    private void ModeVisibility_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings || sender is not CheckBox { Tag: string mode } check) return;
        if (check.IsChecked == true) _settings.HiddenModes.RemoveAll(name => name == mode);
        else
        {
            var visibleCount = _settings.ModeOrder.Count(name => !_settings.HiddenModes.Contains(name));
            if (visibleCount <= 1)
            {
                _loadingSettings = true;
                check.IsChecked = true;
                _loadingSettings = false;
                SettingsStatusText.Text = "Keep at least one mode visible.";
                return;
            }
            if (!_settings.HiddenModes.Contains(mode)) _settings.HiddenModes.Add(mode);
        }
        ApplyModeLayout();
        if (check.IsChecked != true && GetModePanel(mode)?.Visibility == Visibility.Visible)
        {
            var nextMode = _settings.ModeOrder.First(name => !_settings.HiddenModes.Contains(name));
            if (GetModePanel(nextMode) is { } nextPanel) ShowPanel(nextPanel);
        }
        SaveSettings();
    }

    private void MoveModeEarlier_Click(object sender, RoutedEventArgs e) => MoveSelectedMode(-1);
    private void MoveModeLater_Click(object sender, RoutedEventArgs e) => MoveSelectedMode(1);

    private void MoveSelectedMode(int direction)
    {
        var index = ModeOrderList.SelectedIndex;
        var target = index + direction;
        if (index < 0 || target < 0 || target >= _settings.ModeOrder.Count) return;
        (_settings.ModeOrder[index], _settings.ModeOrder[target]) = (_settings.ModeOrder[target], _settings.ModeOrder[index]);
        ModeOrderList.Items.Clear();
        foreach (var mode in _settings.ModeOrder) ModeOrderList.Items.Add(mode);
        ModeOrderList.SelectedIndex = target;
        ApplyModeLayout();
        SaveSettings();
    }

    private void ApplyModeLayout()
    {
        var map = new Dictionary<string, Button>
        {
            ["Today"] = TodayNavButton, ["Media"] = MediaNavButton, ["Planner"] = PlannerNavButton,
            ["Focus"] = FocusNavButton, ["Notes"] = NotesNavButton, ["Controls"] = ControlsNavButton,
            ["Clipboard"] = ClipboardNavButton, ["Launch"] = LaunchNavButton, ["Alerts"] = AlertsNavButton,
            ["Settings"] = SettingsNavButton
        };
        ModeTabGrid.Children.Clear();
        var all = new[] { "Today", "Media", "Planner", "Focus", "Notes", "Controls", "Clipboard", "Launch", "Alerts", "Settings" };
        foreach (var name in _settings.ModeOrder.Concat(all).Distinct().Where(map.ContainsKey))
        {
            var button = map[name];
            button.Visibility = _settings.HiddenModes.Contains(name) ? Visibility.Collapsed : Visibility.Visible;
            ModeTabGrid.Children.Add(button);
        }
    }

    private void UpdateClipboardCapture(bool wasEnabled, bool isEnabled)
    {
        if (wasEnabled == isEnabled) return;
        if (isEnabled)
        {
            _clipboardHistory.Clear();
            _clipboardHistory.AddRange(ReadJson(_clipboardPath, new List<ClipboardEntry>()));
            if (_windowSource is not null) AddClipboardFormatListener(_windowSource.Handle);
        }
        else if (!isEnabled)
        {
            if (_windowSource is not null) RemoveClipboardFormatListener(_windowSource.Handle);
            _clipboardHistory.Clear();
        }
        RefreshClipboardList();
    }

    private void SetLaunchAtStartup(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (key is null) return;
            if (enabled)
                key.SetValue("MicaNotch", $"\"{Environment.ProcessPath}\"");
            else
                key.DeleteValue("MicaNotch", throwOnMissingValue: false);
        }
        catch
        {
            SettingsStatusText.Text = "Couldn’t change the Windows sign-in setting.";
        }
    }

    private void ApplyAccent()
    {
        var color = _settings.AccentName switch
        {
            "Blue" => Color.FromRgb(120, 180, 255),
            "Mint" => Color.FromRgb(120, 225, 190),
            "Rose" => Color.FromRgb(245, 145, 185),
            _ => Color.FromRgb(184, 166, 255)
        };
        Application.Current.Resources["Accent"] = color;
        Application.Current.Resources["AccentBrush"] = new SolidColorBrush(color);
        AccentIndicator.Background = new SolidColorBrush(color);
        if (AccentIndicator.Effect is DropShadowEffect glow)
        {
            var updatedGlow = glow.CloneCurrentValue();
            updatedGlow.Color = color;
            AccentIndicator.Effect = updatedGlow;
        }
    }

    private double GetCollapsedWidth() => _settings.UseNotchStyle ? 300d : 270d;

    private void ApplyWindowStyle()
    {
        if (_settings.UseNotchStyle)
        {
            Shell.Margin = new Thickness(0);
            Shell.CornerRadius = new CornerRadius(0, 0, 30, 30);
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

        // Also accepts the v1.3 values (220/320/420) and upgrades them to the smoother presets.
        _settings.AnimationMilliseconds = _settings.AnimationMilliseconds switch
        {
            220 => 340,
            320 => 480,
            420 => 620,
            340 or 480 or 620 or 760 => _settings.AnimationMilliseconds,
            _ => 620
        };
        _loadingSettings = true;
        if (_settings.ModeOrder is null || _settings.ModeOrder.Count == 0)
            _settings.ModeOrder = new List<string> { "Today", "Media", "Planner", "Focus", "Notes", "Controls", "Clipboard", "Launch", "Alerts", "Settings" };
        var allModes = new[] { "Today", "Media", "Planner", "Focus", "Notes", "Controls", "Clipboard", "Launch", "Alerts", "Settings" };
        _settings.ModeOrder = _settings.ModeOrder.Where(allModes.Contains).Distinct().Concat(allModes).Distinct().ToList();
        _settings.HiddenModes ??= new List<string>();
        _settings.HiddenModes = _settings.HiddenModes.Where(allModes.Contains).Distinct().ToList();
        _settings.DisplayDeviceName ??= "primary";
        _settings.AccentName ??= "Violet";
        _settings.WeatherCity ??= string.Empty;
        NotchStyleOption.IsChecked = _settings.UseNotchStyle;
        FloatingStyleOption.IsChecked = !_settings.UseNotchStyle;
        OpenOnHoverOption.IsChecked = _settings.OpenOnHover;
        StartHiddenOption.IsChecked = _settings.StartHiddenToTray;
        LaunchAtStartupOption.IsChecked = _settings.LaunchAtStartup;
        CaptureClipboardOption.IsChecked = _settings.CaptureClipboardText;
        ShowNotificationContentsOption.IsChecked = _settings.ShowNotificationContents;
        QuietHoursOption.IsChecked = _settings.QuietHours;
        AnimationPacingOption.SelectedIndex = _settings.AnimationMilliseconds switch
        {
            620 => 0,
            760 => 1,
            480 => 2,
            _ => 3
        };
        ReducedMotionOption.IsChecked = _settings.ReducedMotion;
        BetaModeOption.IsChecked = _settings.BetaMode;
        GlanceText.Visibility = _settings.BetaMode ? Visibility.Visible : Visibility.Collapsed;
        AccentOption.SelectedIndex = _settings.AccentName switch { "Blue" => 1, "Mint" => 2, "Rose" => 3, _ => 0 };
        TodayModeVisibleOption.IsChecked = !_settings.HiddenModes.Contains("Today");
        MediaModeVisibleOption.IsChecked = !_settings.HiddenModes.Contains("Media");
        PlannerModeVisibleOption.IsChecked = !_settings.HiddenModes.Contains("Planner");
        ControlsModeVisibleOption.IsChecked = !_settings.HiddenModes.Contains("Controls");
        ClipboardModeVisibleOption.IsChecked = !_settings.HiddenModes.Contains("Clipboard");
        LaunchModeVisibleOption.IsChecked = !_settings.HiddenModes.Contains("Launch");
        AlertsModeVisibleOption.IsChecked = !_settings.HiddenModes.Contains("Alerts");
        FocusModeVisibleOption.IsChecked = !_settings.HiddenModes.Contains("Focus");
        NotesModeVisibleOption.IsChecked = !_settings.HiddenModes.Contains("Notes");
        SettingsModeVisibleOption.IsChecked = !_settings.HiddenModes.Contains("Settings");
        ModeOrderList.Items.Clear();
        foreach (var mode in _settings.ModeOrder) ModeOrderList.Items.Add(mode);
        ApplyModeLayout();
        ApplyAccent();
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

    private void TodayAction_Click(object sender, RoutedEventArgs e)
    {
        if (_isRunning || _focusSessionPaused)
        {
            ShowPanel(FocusPanel);
            if (_focusSessionPaused)
                StartPause_Click(sender, e);
        }
        else if (MediaTitleText.Text != "No active media session")
            ShowPanel(MediaPanel);
        else if (_plannerEntries.Any(item => !item.IsComplete && item.DueAt is not null))
            ShowPanel(PlannerPanel);
        else
            StartQuickFocus();
    }

    private void StartQuickFocus()
    {
        _selectedMinutes = 25;
        _secondsRemaining = 25 * 60;
        _isRunning = true;
        _focusSessionPaused = false;
        _focusStartSeconds = _secondsRemaining;
        _focusStopwatch.Restart();
        _focusTimer.Start();
        StartPauseButton.Content = "Pause session";
        FocusStatusText.Text = "You’ve got this. One minute at a time.";
        UpdateTimerText();
        ShowPanel(FocusPanel);
    }

    private void MediaTransport_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string action }) return;
        var key = action switch { "Previous" => (byte)0xB1, "Next" => (byte)0xB0, _ => (byte)0xB3 };
        keybd_event(key, 0, 0, UIntPtr.Zero);
        keybd_event(key, 0, 2, UIntPtr.Zero);
        MediaSessionStatusText.Text = "Windows media command sent. Track details depend on player support.";
        AddAlert("Media control", action == "PlayPause" ? "Play/pause sent to the active media app." : $"{action} track sent to the active media app.");
    }

    private void SystemControl_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string action }) return;
        var key = action switch { "VolumeDown" => (byte)0xAE, "VolumeUp" => (byte)0xAF, "Mute" => (byte)0xAD, _ => (byte)0 };
        if (key != 0)
        {
            keybd_event(key, 0, 0, UIntPtr.Zero);
            keybd_event(key, 0, 2, UIntPtr.Zero);
            ControlStatusText.Text = action switch { "Mute" => "Mute toggled.", "VolumeUp" => "Volume raised.", _ => "Volume lowered." };
            return;
        }
        var uri = action switch
        {
            "Display" => "ms-settings:display",
            "Wifi" => "ms-settings:network-wifi",
            "Bluetooth" => "ms-settings:bluetooth",
            "Notifications" => "ms-settings:notifications",
            _ => "ms-settings:"
        };
        try { Process.Start(new ProcessStartInfo("explorer.exe", uri) { UseShellExecute = true }); }
        catch { ControlStatusText.Text = "Windows Settings could not be opened."; }
    }

    private void InitializeLaunchButtons()
    {
        LaunchButtonsPanel.Children.Clear();
        AddDefaultLaunchButton("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        AddDefaultLaunchButton("Downloads", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
        AddDefaultLaunchButton("Display settings", "ms-settings:display");
        foreach (var shortcut in _launchShortcuts)
            AddLaunchButton(shortcut);
    }

    private void AddDefaultLaunchButton(string label, string target)
    {
        var button = new Button { Content = label, Style = (Style)FindResource("IslandButton"), Margin = new Thickness(0, 0, 8, 8), Tag = target };
        button.Click += (_, _) => OpenShortcut(target, label);
        LaunchButtonsPanel.Children.Add(button);
    }

    private void AddLaunchButton(LaunchShortcut shortcut)
    {
        var button = new Button { Content = shortcut.Name, Style = (Style)FindResource("IslandButton"), Margin = new Thickness(0, 0, 8, 8), Tag = shortcut.Path, ToolTip = shortcut.Path };
        button.Click += (_, _) => OpenShortcut(shortcut.Path, shortcut.Name);
        var menu = new ContextMenu();
        var remove = new MenuItem { Header = "Remove shortcut" };
        remove.Click += (_, _) =>
        {
            _launchShortcuts.RemoveAll(item => string.Equals(item.Path, shortcut.Path, StringComparison.OrdinalIgnoreCase));
            WriteJson(_launchPath, _launchShortcuts);
            InitializeLaunchButtons();
            LaunchStatusText.Text = $"Removed {shortcut.Name}.";
        };
        menu.Items.Add(remove);
        button.ContextMenu = menu;
        LaunchButtonsPanel.Children.Add(button);
    }

    private void AddLaunchShortcut_Click(object sender, RoutedEventArgs e)
    {
        var path = LaunchPathInput.Text.Trim().Trim('"');
        if (!(File.Exists(path) || Directory.Exists(path)))
        {
            LaunchStatusText.Text = "Choose an existing app shortcut, app file, or folder.";
            return;
        }
        var extension = Path.GetExtension(path);
        if (!Directory.Exists(path) && extension is not (".exe" or ".lnk" or ".url"))
        {
            LaunchStatusText.Text = "Pin an app (.exe), shortcut (.lnk/.url), or folder.";
            return;
        }
        var name = Directory.Exists(path) ? new DirectoryInfo(path).Name : Path.GetFileNameWithoutExtension(path);
        if (_launchShortcuts.All(s => !string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase)))
            _launchShortcuts.Add(new LaunchShortcut { Name = name, Path = path });
        WriteJson(_launchPath, _launchShortcuts);
        LaunchPathInput.Clear();
        InitializeLaunchButtons();
        LaunchStatusText.Text = $"Pinned {name}. Right-click a shortcut to remove it.";
    }

    private void OpenShortcut(string path, string name)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { AddAlert("Couldn’t open shortcut", $"{name}: {ex.Message}"); }
    }

    private async void Weather_Click(object sender, RoutedEventArgs e)
    {
        var city = WeatherCityInput.Text.Trim();
        if (city.Length == 0)
        {
            WeatherResultText.Text = "Enter a city name first.";
            return;
        }
        WeatherResultText.Text = "Looking up the city…";
        try
        {
            var geoUrl = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(city)}&count=1&language=en&format=json";
            using var geoDoc = JsonDocument.Parse(await Http.GetStringAsync(geoUrl));
            if (!geoDoc.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
            {
                WeatherResultText.Text = "City not found.";
                return;
            }
            var place = results[0];
            var lat = place.GetProperty("latitude").GetDouble();
            var lon = place.GetProperty("longitude").GetDouble();
            var placeName = place.GetProperty("name").GetString() ?? city;
            var isMetric = GetCurrentRegionUsesMetric();
            var unit = isMetric ? "celsius" : "fahrenheit";
            var unitMark = isMetric ? "°C" : "°F";
            var forecastUrl = $"https://api.open-meteo.com/v1/forecast?latitude={lat.ToString(CultureInfo.InvariantCulture)}&longitude={lon.ToString(CultureInfo.InvariantCulture)}&current=temperature_2m,weather_code&temperature_unit={unit}&timezone=auto";
            using var forecastDoc = JsonDocument.Parse(await Http.GetStringAsync(forecastUrl));
            var current = forecastDoc.RootElement.GetProperty("current");
            var temperature = current.GetProperty("temperature_2m").GetDouble();
            var weatherCode = current.GetProperty("weather_code").GetInt32();
            var condition = WeatherDescription(weatherCode);
            _settings.WeatherCity = placeName;
            SaveSettings();
            WeatherGlanceText.Text = $"{placeName} · {temperature:0}{unitMark} · {condition}";
            WeatherResultText.Text = WeatherGlanceText.Text;
        }
        catch
        {
            WeatherResultText.Text = "Weather couldn’t be reached. Check your connection and try again.";
        }
    }

    private static string WeatherDescription(int code) => code switch
    {
        0 => "Clear", 1 or 2 => "Partly cloudy", 3 => "Cloudy", 45 or 48 => "Fog",
        51 or 53 or 55 => "Drizzle", 61 or 63 or 65 => "Rain", 71 or 73 or 75 or 77 => "Snow",
        80 or 81 or 82 => "Showers", 95 or 96 or 99 => "Thunderstorms", _ => "Current conditions"
    };

    private static bool GetCurrentRegionUsesMetric()
    {
        try { return new RegionInfo(CultureInfo.CurrentCulture.Name).IsMetric; }
        catch
        {
            try { return RegionInfo.CurrentRegion.IsMetric; }
            catch { return true; }
        }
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

        _trayIconImage = CreateTrayIcon();
        _trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Icon = _trayIconImage,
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

    private static System.Drawing.Icon CreateTrayIcon()
    {
        using var bitmap = new System.Drawing.Bitmap(32, 32);
        using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            graphics.Clear(System.Drawing.Color.Transparent);
            using var background = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(18, 19, 25));
            using var border = new System.Drawing.Pen(System.Drawing.Color.FromArgb(90, 255, 255, 255), 1.2f);
            using var shape = RoundedRectangle(2, 2, 28, 28, 8);
            graphics.FillPath(background, shape);
            graphics.DrawPath(border, shape);

            var accent = (Color)Application.Current.Resources["Accent"];
            using var markBrush = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(accent.R, accent.G, accent.B));
            using var mark = new System.Drawing.Drawing2D.GraphicsPath();
            mark.AddArc(7, 6, 12, 12, 180, 90);
            mark.AddLine(13, 6, 24, 6);
            mark.AddArc(18, 6, 8, 12, 270, 90);
            mark.AddLine(26, 12, 26, 17);
            mark.AddArc(18, 13, 8, 8, 0, 90);
            mark.AddLine(22, 21, 13, 21);
            mark.AddArc(7, 17, 12, 12, 90, 90);
            mark.CloseFigure();
            graphics.FillPath(markBrush, mark);
        }

        var handle = bitmap.GetHicon();
        try
        {
            using var borrowedIcon = System.Drawing.Icon.FromHandle(handle);
            return (System.Drawing.Icon)borrowedIcon.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    private static System.Drawing.Drawing2D.GraphicsPath RoundedRectangle(float x, float y, float width, float height, float radius)
    {
        var path = new System.Drawing.Drawing2D.GraphicsPath();
        var diameter = radius * 2;
        path.AddArc(x, y, diameter, diameter, 180, 90);
        path.AddArc(x + width - diameter, y, diameter, diameter, 270, 90);
        path.AddArc(x + width - diameter, y + height - diameter, diameter, diameter, 0, 90);
        path.AddArc(x, y + height - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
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
        _focusSessionPaused = false;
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
            _focusSessionPaused = false;
            _focusStartSeconds = _secondsRemaining;
            _focusStopwatch.Restart();
            _focusTimer.Start();
            StartPauseButton.Content = "Pause session";
            FocusStatusText.Text = "You’ve got this. One minute at a time.";
        }
        else
        {
            _focusSessionPaused = true;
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
        _focusSessionPaused = false;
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
            _focusSessionPaused = false;
            StartPauseButton.Content = "Start again";
            FocusStatusText.Text = "Session complete. Nice work.";
            AddAlert("Focus session complete", "Your focus timer finished.");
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
        UpdateGlance();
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
            if (hasBattery && percent is <= 15 && DateTime.Now - _lastLowBatteryAlert > TimeSpan.FromHours(1))
            {
                _lastLowBatteryAlert = DateTime.Now;
                AddAlert("Low battery", $"Battery is at {percent}%.");
            }
        }
        catch
        {
            BatteryText.Text = "—";
            HomeBatteryText.Text = "Unavailable";
            PowerStateText.Text = string.Empty;
            BatteryProgress.Value = 0;
        }
    }

    private void UpdateGlance()
    {
        var next = _plannerEntries.Where(item => !item.IsComplete && item.DueAt is not null)
            .OrderBy(item => item.DueAt).FirstOrDefault();
        if (_isRunning || _focusSessionPaused)
        {
            var timeLeft = $"{_secondsRemaining / 60:00}:{_secondsRemaining % 60:00}";
            TodayActionLabel.Text = _focusSessionPaused ? "FOCUS PAUSED" : "FOCUS SESSION";
            TodayActionTitle.Text = _focusSessionPaused ? $"Paused · {timeLeft} left" : $"{timeLeft} remaining";
            TodayActionButton.Content = _focusSessionPaused ? "Resume focus  →" : "Open focus  →";
            if (_settings.BetaMode) GlanceText.Text = $"{(_focusSessionPaused ? "Paused" : "Focus")} · {timeLeft}";
        }
        else if (MediaTitleText.Text != "No active media session")
        {
            TodayActionLabel.Text = "NOW PLAYING";
            TodayActionTitle.Text = MediaTitleText.Text;
            TodayActionButton.Content = "Open media  →";
            if (_settings.BetaMode) GlanceText.Text = $"{MediaSessionStatusText.Text} · {MediaTitleText.Text}";
        }
        else if (next?.DueAt is DateTime due)
        {
            var when = due.Date == DateTime.Today ? due.ToString("t") : due.ToString("ddd, t");
            TodayActionLabel.Text = "UP NEXT";
            TodayActionTitle.Text = next.Title;
            TodayActionButton.Content = $"Open planner · {when}  →";
            if (_settings.BetaMode) GlanceText.Text = $"Next · {next.Title} · {when}";
        }
        else
        {
            TodayActionLabel.Text = "QUICK FOCUS";
            TodayActionTitle.Text = "Make a little space.";
            TodayActionButton.Content = "Start 25 min  →";
            if (_settings.BetaMode) GlanceText.Text = "Ready · no upcoming tasks";
        }
    }

    private async Task RefreshMediaSessionAsync()
    {
        if (_mediaRefreshInProgress) return;
        _mediaRefreshInProgress = true;
        var mediaDetailsUpdated = false;
        try
        {
            var manager = await Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = manager.GetCurrentSession();
            if (session is null)
            {
                MediaTitleText.Text = "No active media session";
                MediaArtistText.Text = "Windows media details appear here when a player is active.";
                MediaSessionStatusText.Text = "No active session";
                MediaProgress.Value = 0;
                MediaArtworkImage.Source = null;
                _mediaArtworkKey = string.Empty;
                return;
            }

            var properties = await session.TryGetMediaPropertiesAsync();
            MediaTitleText.Text = string.IsNullOrWhiteSpace(properties.Title) ? "Untitled track" : properties.Title;
            MediaArtistText.Text = !string.IsNullOrWhiteSpace(properties.Artist) ? properties.Artist
                : !string.IsNullOrWhiteSpace(properties.AlbumTitle) ? properties.AlbumTitle : "Artist unavailable";
            var playback = session.GetPlaybackInfo().PlaybackStatus;
            MediaSessionStatusText.Text = playback switch
            {
                Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => "Playing",
                Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => "Paused",
                _ => "Ready"
            };
            MediaPlayPauseButton.Content = playback == Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                ? "❚❚" : "▶";
            var timeline = session.GetTimelineProperties();
            if (timeline.EndTime.Ticks > 0)
                MediaProgress.Value = Math.Clamp(timeline.Position.TotalSeconds / timeline.EndTime.TotalSeconds * 100, 0, 100);
            mediaDetailsUpdated = true;
            UpdateGlance();

            if (properties.Thumbnail is not null)
            {
                var artKey = $"{properties.Title}|{properties.Artist}|{properties.AlbumTitle}";
                if (artKey != _mediaArtworkKey)
                {
                    _mediaArtworkKey = artKey;
                    MediaArtworkImage.Source = null;
                    using var stream = await properties.Thumbnail.OpenReadAsync();
                    if (stream.Size is > 0 and <= 16 * 1024 * 1024)
                    {
                        using var reader = new Windows.Storage.Streams.DataReader(stream.GetInputStreamAt(0));
                        await reader.LoadAsync((uint)stream.Size);
                        var bytes = new byte[checked((int)stream.Size)];
                        reader.ReadBytes(bytes);
                        using var buffer = new MemoryStream(bytes);
                        var bitmap = new BitmapImage();
                        bitmap.BeginInit();
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.StreamSource = buffer;
                        bitmap.EndInit();
                        bitmap.Freeze();
                        MediaArtworkImage.Source = bitmap;
                    }
                }
            }
            else
            {
                MediaArtworkImage.Source = null;
                _mediaArtworkKey = string.Empty;
            }
        }
        catch
        {
            if (mediaDetailsUpdated)
            {
                // Cover art can fail while the track details remain valid; retry it next refresh.
                MediaArtworkImage.Source = null;
                _mediaArtworkKey = string.Empty;
            }
            else
            {
                MediaTitleText.Text = "No active media session";
                MediaArtistText.Text = "Windows media details appear here when a player is active.";
                MediaSessionStatusText.Text = "Session unavailable";
                MediaProgress.Value = 0;
                MediaArtworkImage.Source = null;
                _mediaArtworkKey = string.Empty;
                UpdateGlance();
            }
        }
        finally
        {
            _mediaRefreshInProgress = false;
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
        _reminderTimer.Stop();
        SaveNoteNow();
        SavePlanner();
        if (_settings.CaptureClipboardText) WriteJson(_clipboardPath, _clipboardHistory);
        WriteJson(_alertsPath, _alertHistory);
        if (_windowSource is not null)
        {
            RemoveClipboardFormatListener(_windowSource.Handle);
            _windowSource.RemoveHook(WindowMessageHook);
            _windowSource = null;
        }
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
        _trayIconImage?.Dispose();
        _trayIconImage = null;
    }

    private void UpdateReminderPreview()
    {
        var text = NoteInput?.Text?.Trim() ?? string.Empty;
        ReminderPreview.Text = string.IsNullOrWhiteSpace(text)
            ? "Write a note to keep it close."
            : text.Replace("\r", " ").Replace("\n", " ");
    }

    [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
    [DllImport("user32.dll")] private static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll", EntryPoint = "DestroyIcon")] private static extern bool DestroyIcon(IntPtr iconHandle);

    private sealed class PlannerEntry { public Guid Id { get; set; } public string Title { get; set; } = string.Empty; public DateTime? DueAt { get; set; } public bool IsComplete { get; set; } public bool Notified { get; set; } public bool NotifyWhenDue { get; set; } = true; public string? Link { get; set; } }
    private sealed class ClipboardEntry { public string Text { get; set; } = string.Empty; public bool Pinned { get; set; } public DateTime CopiedAt { get; set; } }
    private sealed class AlertEntry { public string Title { get; set; } = string.Empty; public string Message { get; set; } = string.Empty; public DateTime Time { get; set; } }
    private sealed class LaunchShortcut { public string Name { get; set; } = string.Empty; public string Path { get; set; } = string.Empty; }
    private sealed class MicaSettings
    {
        public bool UseNotchStyle { get; set; } = true;
        public bool OpenOnHover { get; set; } = true;
        public bool StartHiddenToTray { get; set; }
        public bool LaunchAtStartup { get; set; }
        public bool CaptureClipboardText { get; set; }
        public bool ShowNotificationContents { get; set; }
        public bool QuietHours { get; set; } = true;
        public bool ReducedMotion { get; set; }
        public bool BetaMode { get; set; }
        public int AnimationMilliseconds { get; set; } = 620;
        public string DisplayDeviceName { get; set; } = "primary";
        public string AccentName { get; set; } = "Violet";
        public string WeatherCity { get; set; } = string.Empty;
        public List<string> HiddenModes { get; set; } = new();
        public List<string> ModeOrder { get; set; } = new() { "Today", "Media", "Planner", "Focus", "Notes", "Controls", "Clipboard", "Launch", "Alerts", "Settings" };
    }
}


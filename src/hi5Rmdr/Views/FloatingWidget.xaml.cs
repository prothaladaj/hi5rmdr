using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Windows.Controls;
using Hi5Rmdr.Models;
using Hi5Rmdr.ViewModels;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Application = System.Windows.Application;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace Hi5Rmdr.Views;

/// <summary>
/// Code-behind for the floating widget.
/// Manages phase-driven colors, blink animations, and hover expansion.
/// </summary>
public partial class FloatingWidget : Window
{
    private MainViewModel? _vm;
    private DispatcherTimer? _blinkTimer;
    private bool _blinkState;
    private PhaseConfig? _activePhase;
    private bool _isExpanded;
    private bool _showingAlert;
    private DispatcherTimer? _collapseTimer;
    private DateTime _mouseDownTime;
    private ServiceTimerViewModel? _currentUrgent;
    private bool _subscribed;

    // "Find the widget" flash: cycles pure colors so a lost dot is easy to spot.
    private DispatcherTimer? _findTimer;
    private int _findColorIndex;
    private int _findTicksRemaining;
    private bool _finding;
    private static readonly Color[] s_findColors =
    [
        Color.FromRgb(255, 0, 0),   // red
        Color.FromRgb(0, 255, 0),   // green
        Color.FromRgb(0, 0, 255),   // blue
        Color.FromRgb(0, 0, 0)      // black
    ];

    // One reusable brush per hex color, so blink/pulse ticks don't allocate a fresh
    // SolidColorBrush several times a second. NOT frozen — FlashFromSecondInstance animates
    // the foreground/arc brush, and frozen brushes cannot be animated.
    private readonly Dictionary<string, SolidColorBrush> _brushCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Returns a cached brush for the given hex color, or null if the hex is invalid.</summary>
    private SolidColorBrush? GetBrush(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        if (_brushCache.TryGetValue(hex, out var cached)) return cached;

        try
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            _brushCache[hex] = brush;
            return brush;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    // Animation constants
    private const double ExpandedWidth = 194.0;
    private static readonly Duration s_expandDuration = new(TimeSpan.FromMilliseconds(220));
    private static readonly Duration s_collapseDuration = new(TimeSpan.FromMilliseconds(180));

    public FloatingWidget()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _vm = DataContext as MainViewModel;
        if (_vm is null) return;

        // Loaded can fire more than once (e.g. the window is hidden then re-shown), so
        // guard against subscribing the same handlers repeatedly — that would leak and
        // cause UpdatePhaseVisuals to run multiple times per change.
        if (_subscribed) return;
        _subscribed = true;

        _blinkTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _blinkTimer.Tick += OnBlinkTick;

        _collapseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _collapseTimer.Tick += (s, ev) =>
        {
            _collapseTimer.Stop();
            if (_isExpanded && !_showingAlert) AnimateCollapse();
        };

        _vm.PropertyChanged += OnVmChanged;
        _vm.TimerExpired += OnTimerExpired;

        // Re-apply the per-layout position when a monitor is docked/undocked while running.
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        _currentUrgent = _vm.MostUrgent;
        if (_currentUrgent != null) _currentUrgent.PropertyChanged += OnUrgentTimerChanged;

        RestoreWidgetPosition();
        UpdatePhaseVisuals();

        // Startup "find the widget" flash (0 = disabled).
        PlayFindAnimation(_vm.Settings.FindDotSeconds);
    }

    /// <summary>
    /// Signature of the current monitor layout: the ordered set of all screen bounds.
    /// Lets us remember a different widget position for the 1-monitor vs 2-monitor (4K dock)
    /// setup — and any other distinct arrangement.
    /// </summary>
    private static string ScreenSignature()
    {
        var screens = System.Windows.Forms.Screen.AllScreens
            .Select(s => s.Bounds)
            .OrderBy(b => b.X).ThenBy(b => b.Y)
            .Select(b => $"{b.X},{b.Y},{b.Width},{b.Height}");
        return string.Join("|", screens);
    }

    /// <summary>Restores the saved position for the CURRENT monitor layout, clamped on-screen.</summary>
    private void RestoreWidgetPosition()
    {
        if (_vm is null) return;
        if (!_vm.Settings.WidgetPositions.TryGetValue(ScreenSignature(), out var pos) || pos.Length < 2) return;

        // Clamp so a stale position can't leave the widget off the visible virtual screen.
        var minX = SystemParameters.VirtualScreenLeft;
        var minY = SystemParameters.VirtualScreenTop;
        var maxX = minX + SystemParameters.VirtualScreenWidth - 24;
        var maxY = minY + SystemParameters.VirtualScreenHeight - 24;
        Left = Math.Clamp(pos[0], minX, maxX);
        Top = Math.Clamp(pos[1], minY, maxY);
    }

    /// <summary>Persists the current widget position under the current monitor layout (if changed).</summary>
    private void SaveWidgetPosition()
    {
        if (_vm is null) return;
        var sig = ScreenSignature();
        if (_vm.Settings.WidgetPositions.TryGetValue(sig, out var pos) && pos.Length >= 2
            && pos[0] == Left && pos[1] == Top) return;
        _vm.Settings.WidgetPositions[sig] = [Left, Top];
        _ = _vm.SaveAsync();
    }

    /// <summary>Re-applies the saved position when monitors are docked/undocked at runtime.</summary>
    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
        => Dispatcher.Invoke(RestoreWidgetPosition);

    // ─── Phase visuals ────────────────────────────────────────────

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.MostUrgent) or nameof(MainViewModel.HasExpired))
        {
            Dispatcher.Invoke(() => 
            {
                if (_currentUrgent != _vm?.MostUrgent)
                {
                    if (_currentUrgent != null) _currentUrgent.PropertyChanged -= OnUrgentTimerChanged;
                    _currentUrgent = _vm?.MostUrgent;
                    if (_currentUrgent != null) _currentUrgent.PropertyChanged += OnUrgentTimerChanged;
                }
                UpdatePhaseVisuals();
            });
        }
    }

    private void OnUrgentTimerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ServiceTimerViewModel.CurrentPhase))
            Dispatcher.Invoke(UpdatePhaseVisuals);
    }

    /// <summary>
    /// Forces an immediate re-apply of phase colors/opacity. Used for live preview from the
    /// Settings window, since editing a color on the *current* phase doesn't change which
    /// phase is active and therefore wouldn't otherwise trigger a visual refresh.
    /// </summary>
    public void RefreshVisuals() => UpdatePhaseVisuals();

    private void UpdatePhaseVisuals()
    {
        if (_vm is null) return;
        if (_finding) return; // don't fight the find-flash; visuals restored when it ends

        var urgent = _vm.MostUrgent;

        // Handle expired
        if (_vm.HasExpired && urgent is not null && !urgent.IsExpiredAcknowledged)
        {
            ShowExpiredAlert(urgent);
            return;
        }

        if (_showingAlert) HideAlert();

        var phase = urgent?.CurrentPhase;
        
        if (urgent is not null && urgent.IsExpired && urgent.IsExpiredAcknowledged)
        {
             StopBlink();
             if (phase != null)
             {
                 ApplyColors(phase.ForegroundColor, phase.BackgroundColor);
                 OuterBorder.Opacity = _isExpanded ? phase.OpacityExpanded : phase.OpacityCollapsed;
             }
             return;
        }

        if (phase is null)
        {
            ApplyColors("#888888", "#E0E0E0");
            StopBlink();
            OuterBorder.Opacity = _isExpanded ? 0.95 : 0.80;
            return;
        }

        ApplyColors(phase.ForegroundColor, phase.BackgroundColor);

        if (phase.BlinkMode != BlinkMode.None && phase != _activePhase)
            StartBlink(phase);
        else if (phase.BlinkMode == BlinkMode.None)
            StopBlink();

        _activePhase = phase;
        OuterBorder.Opacity = _isExpanded ? phase.OpacityExpanded : phase.OpacityCollapsed;
    }

    private void ApplyColors(string fgHex, string bgHex)
    {
        var fgBrush = GetBrush(fgHex);
        var bgBrush = GetBrush(bgHex);
        if (fgBrush is null || bgBrush is null) return; // invalid hex — leave current colors

        var bg = bgBrush.Color;
        BgBrush.Color = bg;
        TimeText.Foreground = fgBrush;
        ProgressRing.ArcBrush = fgBrush;

        // Adapt expanded panel text to background brightness (perceived luminance).
        var bright = bg.R * 0.299 + bg.G * 0.587 + bg.B * 0.114;
        var panelFgHex = bright > 128 ? "#202020" : "#E8E8E8";
        var panelBrush = GetBrush(panelFgHex);
        if (panelBrush is not null)
            ExpandedContent.SetValue(TextBlock.ForegroundProperty, panelBrush);
    }

    // ─── Blink engine ─────────────────────────────────────────────

    private void StartBlink(PhaseConfig phase)
    {
        if (_blinkTimer is null) return;
        _blinkTimer.Interval = TimeSpan.FromMilliseconds(phase.BlinkIntervalMs);
        _activePhase = phase;
        _blinkState = false;
        _blinkTimer.Start();
    }

    private void StopBlink()
    {
        _blinkTimer?.Stop();
        _blinkState = false;
    }

    // Toggles colors each interval to produce the blink/pulse effect.
    // Brushes come from the per-color cache (GetBrush), so this runs allocation-free.
    private void OnBlinkTick(object? sender, EventArgs e)
    {
        if (_activePhase is null) return;
        _blinkState = !_blinkState;

        if (_activePhase.BlinkMode == BlinkMode.PulseForeground)
        {
            var hex = _blinkState ? _activePhase.BackgroundColor : _activePhase.ForegroundColor;
            var brush = GetBrush(hex);
            if (brush is not null)
            {
                TimeText.Foreground = brush;
                ProgressRing.ArcBrush = brush;
            }
        }
        else if (_activePhase.BlinkMode == BlinkMode.AlternateDual)
        {
            if (_blinkState)
                ApplyColors(_activePhase.BlinkSecondaryColor, _activePhase.ForegroundColor);
            else
                ApplyColors(_activePhase.ForegroundColor, _activePhase.BackgroundColor);
        }
    }

    // ─── Expired alert ────────────────────────────────────────────

    private void ShowExpiredAlert(ServiceTimerViewModel timer)
    {
        if (_showingAlert) return;
        _showingAlert = true;

        // Show a balloon tip from the tray (handled in App.xaml.cs)
        // Here we just flash the widget and force expand
        if (!_isExpanded) AnimateExpand();

        Activate();
        Topmost = true;

        var title = Application.Current.Resources["AlertExpiredTitle"] as string ?? "⏰ hi5Rmdr";
        var msgTemplate = Application.Current.Resources["AlertExpiredMsg"] as string ?? "Service \"{0}\" has expired!";

        // Show Windows notification via tray (CurrentCulture: this text is user-facing).
        if (Application.Current is App app)
        {
            app.ShowBalloon(title, string.Format(System.Globalization.CultureInfo.CurrentCulture, msgTemplate, timer.ServiceName));
        }
    }

    private void HideAlert()
    {
        _showingAlert = false;
    }

    // ─── Hover expand/collapse ────────────────────────────────────

    private void OnWidgetMouseEnter(object sender, MouseEventArgs e)
    {
        _collapseTimer?.Stop();
    }

    private void OnWidgetMouseLeave(object sender, MouseEventArgs e)
    {
        if (_isExpanded && !_showingAlert) _collapseTimer?.Start();
    }

    private void AnimateExpand()
    {
        ExpandWrapper.Visibility = Visibility.Visible;
        // Measure expanded width dynamically
        ExpandedContent.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        var targetWidth = ExpandedContent.DesiredSize.Width;

        // Give a little padding space
        targetWidth += 8;

        var widthAnim = new DoubleAnimation(0, targetWidth, s_expandDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var opacityAnim = new DoubleAnimation(0, 1, s_expandDuration);

        ExpandWrapper.BeginAnimation(WidthProperty, widthAnim);
        ExpandedContent.BeginAnimation(OpacityProperty, opacityAnim);
        OuterBorder.BeginAnimation(OpacityProperty, new DoubleAnimation(_activePhase?.OpacityCollapsed ?? 0.80, _activePhase?.OpacityExpanded ?? 0.95, s_expandDuration));
        _isExpanded = true;
    }

    private void AnimateCollapse()
    {
        var widthAnim = new DoubleAnimation(ExpandWrapper.ActualWidth, 0, s_collapseDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        var opacityAnim = new DoubleAnimation(1, 0, new Duration(TimeSpan.FromMilliseconds(100)));
        widthAnim.Completed += (s, e) => ExpandWrapper.Visibility = Visibility.Collapsed;

        ExpandedContent.BeginAnimation(OpacityProperty, opacityAnim);
        ExpandWrapper.BeginAnimation(WidthProperty, widthAnim);
        OuterBorder.BeginAnimation(OpacityProperty, new DoubleAnimation(_activePhase?.OpacityExpanded ?? 0.95, _activePhase?.OpacityCollapsed ?? 0.80, s_collapseDuration));
        _isExpanded = false;
    }

    // ─── Interactions ─────────────────────────────────────────────

    // Left-button handler that disambiguates double-click / drag / click:
    //   - 2 clicks      -> open Settings
    //   - press + move  -> DragMove() (blocks until the mouse is released)
    //   - press + quick release (<250ms, no real drag) -> treat as a click:
    //     acknowledge an expired alert and toggle the hover panel.
    private void OnDragMove(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            OpenSettings();
            return;
        }
        else if (e.ButtonState == MouseButtonState.Pressed)
        {
            // DragMove blocks here; we measure elapsed time to tell a click from a drag.
            _mouseDownTime = DateTime.UtcNow;
            DragMove();
            SaveWidgetPosition(); // persist new location after a drag (no-op if unchanged)
            if ((DateTime.UtcNow - _mouseDownTime).TotalMilliseconds < 250)
            {
                var urgent = _vm?.MostUrgent;
                if (urgent != null && urgent.IsExpired && !urgent.IsExpiredAcknowledged)
                {
                    urgent.Acknowledge();
                }

                if (!_isExpanded) AnimateExpand();
                else { _collapseTimer?.Stop(); AnimateCollapse(); }
            }
        }
    }

    private void OnAddKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _vm?.AddServiceCommand.CanExecute(null) == true)
            _vm.AddServiceCommand.Execute(null);
    }

    // ─── "Find the widget" flash ──────────────────────────────────

    /// <summary>
    /// Triggered from the tray menu: flash the widget so a lost dot is easy to locate.
    /// Uses the configured duration, falling back to 3s when the startup flash is disabled (0).
    /// </summary>
    public void TriggerFindWidget()
    {
        var s = _vm?.Settings.FindDotSeconds ?? 0;
        PlayFindAnimation(s > 0 ? s : 3);
    }

    /// <summary>
    /// Brings the widget forward and cycles its circle through pure red/green/blue/black for
    /// <paramref name="seconds"/> seconds, then restores the normal phase visuals. No-op if &lt;= 0.
    /// </summary>
    public void PlayFindAnimation(int seconds)
    {
        if (seconds <= 0) return;

        // Make sure it's actually visible and on top before flashing.
        Visibility = Visibility.Visible;
        Topmost = true;
        Activate();

        StopBlink(); // pause phase blinking while we own the colors
        _finding = true;

        const double intervalMs = 180.0;
        _findColorIndex = 0;
        _findTicksRemaining = Math.Max(1, (int)(seconds * 1000.0 / intervalMs));

        _findTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(intervalMs) };
        _findTimer.Tick -= OnFindTick;
        _findTimer.Tick += OnFindTick;
        _findTimer.Stop();
        _findTimer.Start();

        OnFindTick(this, EventArgs.Empty); // paint the first color immediately
    }

    private void OnFindTick(object? sender, EventArgs e)
    {
        if (_findTicksRemaining-- <= 0)
        {
            _findTimer?.Stop();
            if (_findTimer is not null) _findTimer.Tick -= OnFindTick;
            _finding = false;
            _activePhase = null;   // force re-evaluation so blink resumes if the phase blinks
            UpdatePhaseVisuals();  // restore correct phase colors / blink
            return;
        }

        var c = s_findColors[_findColorIndex++ % s_findColors.Length];
        BgBrush.Color = c;
        // Keep the foreground readable against the flashing background.
        var fg = c == s_findColors[3] ? Colors.White : Colors.Black;
        TimeText.Foreground = new SolidColorBrush(fg);
        ProgressRing.ArcBrush = new SolidColorBrush(fg);
    }

    /// <summary>
    /// Swallows left-clicks inside the expanded panel so they don't bubble to the window's
    /// drag/collapse handler. Without this, clicking a label (e.g. the remaining-time text)
    /// collapses the whole panel. Collapse stays available via the circle and mouse-leave.
    /// </summary>
    private void OnExpandedAreaClick(object sender, MouseButtonEventArgs e) => e.Handled = true;

    /// <summary>Clicking a timer's remaining-time label opens the inline hh:mm editor.</summary>
    private void OnTimeLabelClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is ServiceTimerViewModel vm)
            vm.BeginEditTiming();
        e.Handled = true;
    }

    // ─── Quick-restart inline editor ──────────────────────────────

    /// <summary>Focus + select the hh:mm box as soon as it appears (after clicking restart).</summary>
    private void OnRestartInputVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.TextBox tb || !tb.IsVisible) return;
        // Defer to Input priority so focus lands after the element is fully realized.
        tb.Dispatcher.BeginInvoke(new Action(() => { tb.Focus(); tb.SelectAll(); }),
            DispatcherPriority.Input);
    }

    /// <summary>Enter commits the typed length and restarts; Esc cancels the edit.</summary>
    private void OnRestartInputKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not System.Windows.Controls.TextBox tb || tb.DataContext is not ServiceTimerViewModel vm) return;
        if (e.Key == Key.Enter) { vm.CommitEditRestart(); e.Handled = true; }
        else if (e.Key == Key.Escape) { vm.CancelEditRestart(); e.Handled = true; }
    }

    /// <summary>Clicking away abandons the edit (reverts to the restart button).</summary>
    private void OnRestartInputLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is System.Windows.Controls.TextBox tb && tb.DataContext is ServiceTimerViewModel vm) vm.CancelEditRestart();
    }

    private void OnAddClicked(object sender, RoutedEventArgs e) => AddNameBox.Focus();

    private void OnOpenSettings(object sender, RoutedEventArgs e) => OpenSettings();

    private void OnExitApp(object sender, RoutedEventArgs e) => Application.Current.Shutdown();

    private void OpenSettings()
    {
        foreach (Window w in Application.Current.Windows)
        {
            if (w is SettingsWindow sw) { sw.Activate(); return; }
        }
        new SettingsWindow { DataContext = _vm }.Show();
    }

    private void OnTimerExpired(object? sender, ServiceTimerViewModel timer)
    {
        Dispatcher.Invoke(() => ShowExpiredAlert(timer));
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Visibility = Visibility.Hidden;
    }

    public void FlashFromSecondInstance()
    {
        if (!_isExpanded) AnimateExpand();
        Activate();
        
        var oldColor = ((SolidColorBrush)TimeText.Foreground).Color;
        var colorAnim = new ColorAnimation(Colors.Red, oldColor, new Duration(TimeSpan.FromSeconds(1)));
        TimeText.Foreground.BeginAnimation(SolidColorBrush.ColorProperty, colorAnim);
        if (ProgressRing.ArcBrush is SolidColorBrush solidArc)
        {
            var arcAnim = new ColorAnimation(Colors.Red, solidArc.Color, new Duration(TimeSpan.FromSeconds(1)));
            ProgressRing.ArcBrush.BeginAnimation(SolidColorBrush.ColorProperty, arcAnim);
        }

        var scaleTrans = new ScaleTransform(1.0, 1.0);
        DotGrid.RenderTransform = scaleTrans;
        DotGrid.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);

        var scaleAnim = new DoubleAnimation(1.3, 1.0, new Duration(TimeSpan.FromSeconds(0.5)))
        {
            EasingFunction = new BounceEase { Bounces = 2, Bounciness = 2 }
        };
        scaleTrans.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
        scaleTrans.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
    }
}

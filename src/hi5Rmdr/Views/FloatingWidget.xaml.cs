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

        _currentUrgent = _vm.MostUrgent;
        if (_currentUrgent != null) _currentUrgent.PropertyChanged += OnUrgentTimerChanged;

        UpdatePhaseVisuals();
    }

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

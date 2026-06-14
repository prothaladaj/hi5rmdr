namespace Hi5Rmdr.Models;

/// <summary>
/// Application-wide settings including phase colors and defaults.
/// Persisted alongside timer data.
/// </summary>
public sealed class AppSettings
{
    /// <summary>Default timer duration for new services.</summary>
    public TimeSpan DefaultDuration { get; set; } = TimeSpan.FromHours(5);

    /// <summary>Whether to play sound alerts on expiry.</summary>
    public bool SoundEnabled { get; set; } = true;

    /// <summary>System sound type (Asterisk, Exclamation, Beep, Hand, Question).</summary>
    public string NotificationSound { get; set; } = "Exclamation";

    /// <summary>Application language (e.g., "pl", "en").</summary>
    public string Language { get; set; } = "pl";

    /// <summary>Show the seconds component on the collapsed (circle) widget.</summary>
    public bool ShowSecondsCollapsed { get; set; } = true;

    /// <summary>Show the seconds component on the expanded timer list.</summary>
    public bool ShowSecondsExpanded { get; set; } = true;

    /// <summary>Show the inline "add timer" form inside the expanded panel.</summary>
    public bool ShowAddInExpanded { get; set; }

    /// <summary>Widget layout variant: 0=Standard, 1=Compact, 2=Minimal.</summary>
    public int WidgetStyle { get; set; }

    /// <summary>
    /// Diameter (in px, on a 32px canvas) of the phase-colored status dot drawn over the
    /// tray icon. Clamped to a sane range when rendered; 16 ≈ half the icon.
    /// </summary>
    public int TrayDotSize { get; set; } = 16;

    /// <summary>
    /// Saved widget position per monitor layout. Keyed by a "screen signature" (the set of
    /// monitor bounds), so docking/undocking a 4K screen restores the position that belongs
    /// to that specific 1- or 2-monitor configuration. Value is [Left, Top].
    /// </summary>
    public Dictionary<string, double[]> WidgetPositions { get; set; } = new();

    /// <summary>
    /// Duration (seconds) of the "find the widget" color flash played on startup. 0 disables
    /// the startup flash. The tray menu can still trigger the flash regardless of this value.
    /// </summary>
    public int FindDotSeconds { get; set; } = 3;

    /// <summary>
    /// Ordered list of visual phases (sorted ascending by threshold).
    /// The first phase whose threshold >= remaining time is the active phase.
    /// </summary>
    public List<PhaseConfig> Phases { get; set; } = CreateDefaultPhases();

    /// <summary>
    /// Creates the default 6-phase configuration for a 5-hour timer.
    /// NOTE: the list is declared from the MOST urgent (smallest threshold) to the
    /// least urgent, because phase resolution stops at the first phase whose
    /// threshold is >= the remaining time (see <see cref="Hi5Rmdr.ViewModels.ServiceTimerViewModel.Refresh"/>).
    /// Thresholds below match the actual values configured here:
    ///   1. Final (&lt;= 30s):   green on white, alternating blink
    ///   2. Critical (&lt;= 2min): green pulse on dark gray
    ///   3. Urgent (&lt;= 15min):  green on dark gray, steady
    ///   4. Warning (&lt;= 30min): light green on dark gray, steady
    ///   5. Approaching (&lt;= 1h): white on dark gray, steady
    ///   6. Normal (&lt;= 5h):     white on light gray, steady
    /// </summary>
    public static List<PhaseConfig> CreateDefaultPhases() =>
    [
        new()
        {
            Name = "Final",
            RemainingThreshold = TimeSpan.FromSeconds(30),
            ForegroundColor = "#00FF00",
            BackgroundColor = "#FFFFFF",
            BlinkMode = BlinkMode.AlternateDual,
            BlinkIntervalMs = 400,
            BlinkSecondaryColor = "#FFFFFF"
        },
        new()
        {
            Name = "Critical",
            RemainingThreshold = TimeSpan.FromMinutes(2),
            ForegroundColor = "#00CC00",
            BackgroundColor = "#505050",
            BlinkMode = BlinkMode.PulseForeground,
            BlinkIntervalMs = 800,
            BlinkSecondaryColor = "#505050"
        },
        new()
        {
            Name = "Urgent",
            RemainingThreshold = TimeSpan.FromMinutes(15),
            ForegroundColor = "#00CC00",
            BackgroundColor = "#505050",
            BlinkMode = BlinkMode.None,
            BlinkIntervalMs = 500,
            BlinkSecondaryColor = "#505050"
        },
        new()
        {
            Name = "Warning",
            RemainingThreshold = TimeSpan.FromMinutes(30),
            ForegroundColor = "#90EE90",
            BackgroundColor = "#505050",
            BlinkMode = BlinkMode.None,
            BlinkIntervalMs = 500,
            BlinkSecondaryColor = "#505050"
        },
        new()
        {
            Name = "Approaching",
            RemainingThreshold = TimeSpan.FromHours(1),
            ForegroundColor = "#FFFFFF",
            BackgroundColor = "#505050",
            BlinkMode = BlinkMode.None,
            BlinkIntervalMs = 500,
            BlinkSecondaryColor = "#505050"
        },
        new()
        {
            Name = "Normal",
            RemainingThreshold = TimeSpan.FromHours(5),
            ForegroundColor = "#FFFFFF",
            BackgroundColor = "#D0D0D0",
            BlinkMode = BlinkMode.None,
            BlinkIntervalMs = 500,
            BlinkSecondaryColor = "#D0D0D0"
        }
    ];
}

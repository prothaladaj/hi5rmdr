namespace Hi5Rmdr.Models;

/// <summary>
/// Defines how a timer phase blinks.
/// </summary>
public enum BlinkMode
{
    /// <summary>No blinking — steady colors.</summary>
    None,

    /// <summary>Pulses foreground color against background (e.g., green pulsing on dark gray).</summary>
    PulseForeground,

    /// <summary>Alternates between foreground and a secondary color (e.g., green ↔ white).</summary>
    AlternateDual
}

/// <summary>
/// Configuration for a single visual phase of the timer countdown.
/// Phases are matched by remaining time: the phase with the smallest
/// threshold that is still >= remaining time wins.
/// </summary>
public sealed class PhaseConfig
{
    /// <summary>Human-readable phase name (e.g., "Normal", "Warning").</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Phase activates when remaining time is less than or equal to this threshold.
    /// Phases are evaluated ascending by threshold — first match wins.
    /// </summary>
    public TimeSpan RemainingThreshold { get; set; }

    /// <summary>Foreground (arc/text) color as hex, e.g., "#FFFFFF".</summary>
    public string ForegroundColor { get; set; } = "#FFFFFF";

    /// <summary>Background (circle fill) color as hex, e.g., "#D0D0D0".</summary>
    public string BackgroundColor { get; set; } = "#D0D0D0";

    /// <summary>Blinking behavior for this phase.</summary>
    public BlinkMode BlinkMode { get; set; } = BlinkMode.None;

    /// <summary>Blink interval in milliseconds (used when BlinkMode != None).</summary>
    public int BlinkIntervalMs { get; set; } = 500;

    /// <summary>Secondary color for AlternateDual blink mode.</summary>
    public string BlinkSecondaryColor { get; set; } = "#FFFFFF";

    /// <summary>Widget opacity while collapsed to the circle (0..1).</summary>
    public double OpacityCollapsed { get; set; } = 0.8;

    /// <summary>Widget opacity while the hover panel is expanded (0..1).</summary>
    public double OpacityExpanded { get; set; } = 0.95;
}

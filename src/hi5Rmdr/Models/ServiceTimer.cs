using System.Text.Json.Serialization;

namespace Hi5Rmdr.Models;

/// <summary>
/// Domain model representing a tracked service with its timeout configuration.
/// Remaining time is computed from UTC timestamps — survives app restarts without drift.
/// </summary>
public sealed class ServiceTimer
{
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>Full human-readable name of the service.</summary>
    public string ServiceName { get; set; } = string.Empty;

    /// <summary>Total timeout duration. Defaults to 5 hours.</summary>
    public TimeSpan Duration { get; set; } = TimeSpan.FromHours(5);

    /// <summary>
    /// True when the timer counts down a fixed interval (Duration) that can be restarted
    /// from the beginning; false for one-shot "until a target date/time" timers.
    /// Only interval timers offer the quick-restart button after being acknowledged.
    /// </summary>
    public bool IsInterval { get; set; } = true;

    /// <summary>
    /// True once the user has dismissed this timer's expiry alert. Persisted so a restart
    /// does not re-trigger the alarm for an alert that was already acknowledged.
    /// Cleared whenever the timer is (re)started or reset.
    /// </summary>
    public bool ExpiredAcknowledged { get; set; }

    /// <summary>UTC timestamp when the timer was last started. Null if idle.</summary>
    public DateTime? StartedAtUtc { get; set; }

    /// <summary>Remaining time when paused. Null if not paused.</summary>
    public TimeSpan? PausedRemaining { get; set; }

    /// <summary>Optional hex color for visual grouping.</summary>
    public string AccentColor { get; set; } = "#6C63FF";

    /// <summary>Sort order for display.</summary>
    public int SortOrder { get; set; }

    /// <summary>Computes remaining time from UTC timestamps. Zero if expired.</summary>
    [JsonIgnore]
    public TimeSpan Remaining
    {
        get
        {
            if (PausedRemaining.HasValue)
            {
                return PausedRemaining.Value;
            }

            if (StartedAtUtc is null)
            {
                return Duration;
            }

            var elapsed = DateTime.UtcNow - StartedAtUtc.Value;
            var remaining = Duration - elapsed;
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }
    }

    /// <summary>True if the timer is actively counting down or paused mid-count.</summary>
    [JsonIgnore]
    public bool IsActive => StartedAtUtc is not null || PausedRemaining.HasValue;

    /// <summary>True if the countdown has reached zero.</summary>
    [JsonIgnore]
    public bool IsExpired => StartedAtUtc is not null && PausedRemaining is null && Remaining <= TimeSpan.Zero;

    /// <summary>Should this timer automatically reset its duration at the start of a specific day of the week?</summary>
    public bool AutoRenewWeekly { get; set; }

    /// <summary>Name of the phase until which the timer is hidden on the expanded list. Null if always visible.</summary>
    public string? HideUntilPhase { get; set; } = "Approaching";

    /// <summary>Number of times the notification sound repeats when expired.</summary>
    public int SoundRepeats { get; set; } = 3;

    /// <summary>Day of the week on which the timer resets (if AutoRenewWeekly is true).</summary>
    public DayOfWeek RenewDay { get; set; } = DayOfWeek.Monday;

    /// <summary>The UTC timestamp of the last automatic renewal.</summary>
    public DateTime? LastRenewedUtc { get; set; }

    /// <summary>Adjusts the remaining time on the timer by a delta (positive adds time, negative removes time).</summary>
    public void AdjustRemainingTime(TimeSpan delta)
    {
        if (PausedRemaining.HasValue)
        {
            var newRem = PausedRemaining.Value + delta;
            PausedRemaining = newRem > TimeSpan.Zero ? newRem : TimeSpan.Zero;
        }
        else if (StartedAtUtc.HasValue)
        {
            // Adding time means the start point shifts into the future (we started later effectively)
            StartedAtUtc = StartedAtUtc.Value + delta;
        }
        else
        {
            // If idle, modifying the time puts it in a paused state with the adjusted duration
            var newRem = Duration + delta;
            PausedRemaining = newRem > TimeSpan.Zero ? newRem : TimeSpan.Zero;
        }
    }
}

using Hi5Rmdr.Models;

namespace Hi5Rmdr.ViewModels;

/// <summary>
/// ViewModel wrapping a single <see cref="ServiceTimer"/>.
/// Computes the active phase from remaining time against the phase configuration.
/// </summary>
public sealed class ServiceTimerViewModel : ViewModelBase
{
    private readonly ServiceTimer _model;
    private TimeSpan _remaining;
    private double _progress;
    private PhaseConfig? _currentPhase;
    private bool _isExpired;
    private bool _wasExpired;
    private bool _isEditingRestart;
    private string _restartInput = string.Empty;

    public ServiceTimerViewModel(ServiceTimer model)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _remaining = model.Remaining;
        _progress = ComputeProgress();

        // If the timer is loaded already expired AND already acknowledged, treat it as
        // "was expired" so Refresh() does NOT replay the expiry transition (no re-alarm).
        _wasExpired = _model.IsExpired && _model.ExpiredAcknowledged;

        StartCommand = new RelayCommand(Start, () => !_model.IsActive);
        PauseCommand = new RelayCommand(Pause, () => _model.StartedAtUtc is not null && _model.PausedRemaining is null);
        ResumeCommand = new RelayCommand(Resume, () => _model.PausedRemaining is not null);
        ResetCommand = new RelayCommand(Reset);
        // Clicking the restart button turns the cell into an editable hh:mm field.
        RestartCommand = new RelayCommand(BeginEditRestart, () => CanQuickRestart);
        Add5MinsCommand = new RelayCommand(Add5Mins, () => _model.IsActive);
        Add30MinsCommand = new RelayCommand(Add30Mins, () => _model.IsActive);
        Sub5MinsCommand = new RelayCommand(Sub5Mins, () => _model.IsActive);
        Sub30MinsCommand = new RelayCommand(Sub30Mins, () => _model.IsActive);
    }

    /// <summary>Raised when this timer transitions to expired.</summary>
    public event EventHandler? Expired;

    /// <summary>Raised after a user action that changes persisted state (so it can be saved now).</summary>
    public event EventHandler? PersistRequested;

    // --- Bound properties ---

    public Guid Id => _model.Id;

    public string ServiceName
    {
        get => _model.ServiceName;
        set { if (_model.ServiceName != value) { _model.ServiceName = value; OnPropertyChanged(); } }
    }

    public TimeSpan Duration
    {
        get => _model.Duration;
        set { if (_model.Duration != value) { _model.Duration = value; OnPropertyChanged(); } }
    }

    public bool AutoRenewWeekly
    {
        get => _model.AutoRenewWeekly;
        set { if (_model.AutoRenewWeekly != value) { _model.AutoRenewWeekly = value; OnPropertyChanged(); } }
    }

    public int SoundRepeats
    {
        get => _model.SoundRepeats;
        set { if (_model.SoundRepeats != value) { _model.SoundRepeats = value; OnPropertyChanged(); } }
    }

    public DayOfWeek RenewDay
    {
        get => _model.RenewDay;
        set { if (_model.RenewDay != value) { _model.RenewDay = value; OnPropertyChanged(); } }
    }

    public TimeSpan Remaining
    {
        get => _remaining;
        private set => SetProperty(ref _remaining, value);
    }

    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }

    public bool IsActive => _model.IsActive;

    public bool IsExpired
    {
        get => _isExpired;
        private set => SetProperty(ref _isExpired, value);
    }

    public bool IsExpiredAcknowledged
    {
        // Backed by the model so the acknowledgement is persisted and survives restarts.
        get => _model.ExpiredAcknowledged;
        private set
        {
            if (_model.ExpiredAcknowledged == value) return;
            _model.ExpiredAcknowledged = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanQuickRestart));
            OnPropertyChanged(nameof(ShowRemainingTime));
            OnPropertyChanged(nameof(ShowRestartButton));
            OnPropertyChanged(nameof(ShowRestartInput));
        }
    }

    /// <summary>True for fixed-interval timers (eligible for quick restart); false for target-date ones.</summary>
    public bool IsInterval => _model.IsInterval;

    /// <summary>
    /// Show the quick-restart button (instead of the 00:00 time) when an interval timer has
    /// expired and the alert has been acknowledged.
    /// </summary>
    public bool CanQuickRestart => IsExpired && IsExpiredAcknowledged && _model.IsInterval;

    /// <summary>Show the remaining-time text (normal state — not a restart button, not editing).</summary>
    public bool ShowRemainingTime => !CanQuickRestart && !_isEditingRestart;

    /// <summary>Show the restart button (acknowledged interval alarm, not currently being edited).</summary>
    public bool ShowRestartButton => CanQuickRestart && !_isEditingRestart;

    /// <summary>Show the hh:mm edit box (after clicking the time label or the restart button).</summary>
    public bool ShowRestartInput => _isEditingRestart;

    /// <summary>True while the user is typing a new duration into the restart cell.</summary>
    public bool IsEditingRestart
    {
        get => _isEditingRestart;
        private set
        {
            if (SetProperty(ref _isEditingRestart, value))
            {
                OnPropertyChanged(nameof(ShowRemainingTime));
                OnPropertyChanged(nameof(ShowRestartButton));
                OnPropertyChanged(nameof(ShowRestartInput));
            }
        }
    }

    /// <summary>Editable "hh:mm" text shown in the restart input.</summary>
    public string RestartInput
    {
        get => _restartInput;
        set => SetProperty(ref _restartInput, value);
    }

    /// <summary>
    /// Label for the quick-restart button: the timer's initial length, human-readable.
    /// Under an hour shows "↻ 45m"; an hour or more shows "↻ 2:56" (h:mm).
    /// </summary>
    public string QuickRestartLabel
    {
        get
        {
            var d = _model.Duration;
            return d.TotalHours >= 1
                ? $"↻ {(int)d.TotalHours}:{d.Minutes:D2}"
                : $"↻ {d.Minutes}m";
        }
    }

    public bool IsPaused => _model.PausedRemaining is not null;

    public PhaseConfig? CurrentPhase
    {
        get => _currentPhase;
        private set => SetProperty(ref _currentPhase, value);
    }

    public string? HideUntilPhase
    {
        get => _model.HideUntilPhase;
        set 
        { 
            if (_model.HideUntilPhase != value) 
            { 
                _model.HideUntilPhase = value; 
                OnPropertyChanged(); 
                OnPropertyChanged(nameof(IsVisibleOnList)); 
            } 
        }
    }

    public bool IsHiddenUntilPhase
    {
        get => !string.IsNullOrEmpty(_model.HideUntilPhase);
        set 
        { 
            if (value && string.IsNullOrEmpty(_model.HideUntilPhase)) 
            {
                var phases = MainViewModel.GlobalSettings?.Phases;
                var defPhase = phases?.FirstOrDefault(p => p.Name == "Approaching") ?? phases?.FirstOrDefault();
                HideUntilPhase = defPhase?.Name ?? "Approaching";
            }
            else if (!value)
            {
                HideUntilPhase = null;
            }
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Whether this timer should appear in the expanded list.
    /// A timer can be hidden until it reaches a configured phase (HideUntilPhase):
    /// it stays hidden while its current phase is "broader" (larger threshold) than
    /// the hide phase, and becomes visible once it is at or past that phase.
    /// Always visible when expired or while phases are not yet resolved.
    /// NOTE: phases are looked up by Name — see the "magic string" coupling noted in review.
    /// </summary>
    public bool IsVisibleOnList
    {
        get
        {
            if (string.IsNullOrEmpty(HideUntilPhase)) return true;
            if (IsExpired) return true;
            if (CurrentPhase == null) return true;

            var phases = MainViewModel.GlobalSettings?.Phases;
            if (phases == null) return true;

            var hidePhase = phases.FirstOrDefault(p => p.Name == HideUntilPhase);
            if (hidePhase == null) return true;

            // Smaller threshold == closer to expiry == "more urgent" phase.
            return CurrentPhase.RemainingThreshold <= hidePhase.RemainingThreshold;
        }
    }

    /// <summary>
    /// Whether this timer occupies a row in the widget's expanded list. Bound per-row so the
    /// list stays a STABLE ItemsControl over <see cref="MainViewModel.Timers"/> (rows just hide),
    /// instead of regenerating containers every tick — which would steal focus from the inline editor.
    /// </summary>
    public bool IsShownInWidgetList => IsActive && IsVisibleOnList;

    public string RemainingFormatted => FormatTime(Remaining, true);
    public string RemainingFormattedCollapsed => FormatTime(Remaining, MainViewModel.GlobalSettings?.ShowSecondsCollapsed ?? true);
    public string RemainingFormattedExpanded => FormatTime(Remaining, MainViewModel.GlobalSettings?.ShowSecondsExpanded ?? true);

    private static string FormatTime(TimeSpan t, bool showSeconds)
    {
        if (showSeconds)
            return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:D2}:{t.Seconds:D2}" : $"{t.Minutes:D2}:{t.Seconds:D2}";
        else
            return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:D2}" : $"{t.Minutes:D2}m";
    }

    public string AccentColor
    {
        get => _model.AccentColor;
        set { if (_model.AccentColor != value) { _model.AccentColor = value; OnPropertyChanged(); } }
    }

    public RelayCommand StartCommand { get; }
    public RelayCommand PauseCommand { get; }
    public RelayCommand ResumeCommand { get; }
    public RelayCommand ResetCommand { get; }
    public RelayCommand RestartCommand { get; }
    public RelayCommand Add5MinsCommand { get; }
    public RelayCommand Add30MinsCommand { get; }
    public RelayCommand Sub5MinsCommand { get; }
    public RelayCommand Sub30MinsCommand { get; }

    // --- Operations ---

    public void Start()
    {
        _model.StartedAtUtc = DateTime.UtcNow;
        _model.PausedRemaining = null;
        _wasExpired = false;
        IsExpiredAcknowledged = false;
        Refresh(null);
        PersistRequested?.Invoke(this, EventArgs.Empty);
    }

    public void Pause()
    {
        _model.PausedRemaining = _model.Remaining;
        _model.StartedAtUtc = null;
        Refresh(null);
        PersistRequested?.Invoke(this, EventArgs.Empty);
    }

    public void Resume()
    {
        if (_model.PausedRemaining is { } rem)
        {
            // Reconstruct the virtual start point so that
            // Remaining == Duration - (UtcNow - StartedAtUtc) == rem.
            // i.e. pretend the timer started (Duration - rem) ago.
            _model.StartedAtUtc = DateTime.UtcNow - (_model.Duration - rem);
            _model.PausedRemaining = null;
        }
        Refresh(null);
        PersistRequested?.Invoke(this, EventArgs.Empty);
    }

    public void Reset()
    {
        _model.StartedAtUtc = DateTime.UtcNow;
        _model.PausedRemaining = null;
        _wasExpired = false;
        IsExpiredAcknowledged = false;
        Refresh(null);
        PersistRequested?.Invoke(this, EventArgs.Empty);
    }

    public void Add5Mins()
    {
        _model.AdjustRemainingTime(TimeSpan.FromMinutes(5));
        Refresh(null);
    }

    public void Add30Mins()
    {
        _model.AdjustRemainingTime(TimeSpan.FromMinutes(30));
        Refresh(null);
    }

    public void Sub5Mins()
    {
        _model.AdjustRemainingTime(TimeSpan.FromMinutes(-5));
        Refresh(null);
    }

    public void Sub30Mins()
    {
        _model.AdjustRemainingTime(TimeSpan.FromMinutes(-30));
        Refresh(null);
    }

    public void Acknowledge()
    {
        IsExpiredAcknowledged = true;
        PersistRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Edit mode from the restart button — prefilled with the alarm's full length (hh:mm).</summary>
    public void BeginEditRestart()
    {
        if (!CanQuickRestart) return;
        var d = _model.Duration;
        RestartInput = $"{(int)d.TotalHours:D2}:{d.Minutes:D2}";
        IsEditingRestart = true;
    }

    /// <summary>
    /// Edit mode from clicking an active timer's remaining-time label — prefilled with the
    /// current remaining time (hh:mm). Committing restarts the countdown from the typed value.
    /// </summary>
    public void BeginEditTiming()
    {
        if (_isEditingRestart || !IsActive) return;
        var d = Remaining;
        RestartInput = $"{(int)d.TotalHours:D2}:{d.Minutes:D2}";
        IsEditingRestart = true;
    }

    /// <summary>Cancels restart editing, reverting to the restart button.</summary>
    public void CancelEditRestart() => IsEditingRestart = false;

    /// <summary>
    /// Applies the typed hh:mm value (seconds forced to 00) as the new duration and restarts.
    /// Invalid input just cancels the edit.
    /// </summary>
    public void CommitEditRestart()
    {
        if (!_isEditingRestart) return;
        if (TryParseHhMm(RestartInput, out var dur))
        {
            _model.Duration = dur;
            IsEditingRestart = false;
            Reset(); // restart from the new duration; clears acknowledgement + persists
        }
        else
        {
            IsEditingRestart = false; // bad input — abandon edit, keep the timer as-is
        }
    }

    /// <summary>Parses "hh:mm" or "mm" into a TimeSpan with seconds always 00. False if invalid/zero.</summary>
    private static bool TryParseHhMm(string s, out TimeSpan result)
    {
        result = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(s)) return false;

        var parts = s.Trim().Split(':');
        int hours = 0, minutes;
        if (parts.Length == 1)
        {
            if (!int.TryParse(parts[0], out minutes)) return false;
        }
        else if (parts.Length == 2)
        {
            if (!int.TryParse(parts[0], out hours) || !int.TryParse(parts[1], out minutes)) return false;
        }
        else
        {
            return false;
        }

        if (hours < 0 || minutes < 0) return false;
        result = new TimeSpan(hours, minutes, 0); // seconds always 00
        return result > TimeSpan.Zero;
    }

    /// <summary>
    /// Called by the tick engine. Updates computed properties and resolves the active phase.
    /// </summary>
    /// <param name="phases">Sorted ascending by threshold. Null to skip phase update.</param>
    public void Refresh(IReadOnlyList<PhaseConfig>? phases)
    {
        Remaining = _model.Remaining;
        Progress = ComputeProgress();
        IsExpired = _model.IsExpired;
        OnPropertyChanged(nameof(RemainingFormatted));
        OnPropertyChanged(nameof(RemainingFormattedCollapsed));
        OnPropertyChanged(nameof(RemainingFormattedExpanded));
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(IsPaused));
        OnPropertyChanged(nameof(IsExpired));
        OnPropertyChanged(nameof(CanQuickRestart));
        OnPropertyChanged(nameof(ShowRemainingTime));
        OnPropertyChanged(nameof(ShowRestartButton));
        OnPropertyChanged(nameof(ShowRestartInput));
        OnPropertyChanged(nameof(IsVisibleOnList));
        OnPropertyChanged(nameof(IsShownInWidgetList));

        // Resolve phase
        if (phases is not null && _model.IsActive && !_model.IsExpired)
        {
            // Phases are sorted ascending by threshold.
            // First phase where remaining <= threshold is the active one.
            PhaseConfig? matched = null;
            foreach (var p in phases)
            {
                if (Remaining <= p.RemainingThreshold)
                {
                    matched = p;
                    break;
                }
            }
            CurrentPhase = matched ?? phases[^1]; // fallback to broadest
        }
        else if (_model.IsExpired)
        {
            CurrentPhase = phases?.Count > 0 ? phases[0] : null; // most urgent phase
        }

        // Detect expiry transition
        if (IsExpired && !_wasExpired)
        {
            _wasExpired = true;
            IsExpiredAcknowledged = false;
            Expired?.Invoke(this, EventArgs.Empty);
        }
        else if (!IsExpired)
        {
            _wasExpired = false;
        }
    }

    public ServiceTimer ToModel() => _model;

    private double ComputeProgress() =>
        Duration > TimeSpan.Zero ? Math.Clamp(Remaining / Duration, 0.0, 1.0) : 0.0;
}

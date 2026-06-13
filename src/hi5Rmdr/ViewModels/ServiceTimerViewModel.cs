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
    private bool _isExpiredAcknowledged;
    private bool _wasExpired;

    public ServiceTimerViewModel(ServiceTimer model)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _remaining = model.Remaining;
        _progress = ComputeProgress();

        StartCommand = new RelayCommand(Start, () => !_model.IsActive);
        PauseCommand = new RelayCommand(Pause, () => _model.StartedAtUtc is not null && _model.PausedRemaining is null);
        ResumeCommand = new RelayCommand(Resume, () => _model.PausedRemaining is not null);
        ResetCommand = new RelayCommand(Reset);
        Add5MinsCommand = new RelayCommand(Add5Mins, () => _model.IsActive);
        Add30MinsCommand = new RelayCommand(Add30Mins, () => _model.IsActive);
        Sub5MinsCommand = new RelayCommand(Sub5Mins, () => _model.IsActive);
        Sub30MinsCommand = new RelayCommand(Sub30Mins, () => _model.IsActive);
    }

    /// <summary>Raised when this timer transitions to expired.</summary>
    public event EventHandler? Expired;

    // --- Bound properties ---

    public Guid Id => _model.Id;

    public string ServiceName
    {
        get => _model.ServiceName;
        set { if (_model.ServiceName != value) { _model.ServiceName = value; OnPropertyChanged(); } }
    }

    public string ShortName
    {
        get => _model.ShortName;
        set { if (_model.ShortName != value) { _model.ShortName = value; OnPropertyChanged(); } }
    }

    /// <summary>Display label: uses ShortName if available, otherwise the first 6 chars of ServiceName.</summary>
    public string DisplayLabel => !string.IsNullOrWhiteSpace(ShortName)
        ? ShortName
        : (ServiceName.Length > 6 ? ServiceName[..6] : ServiceName);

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
        get => _isExpiredAcknowledged;
        private set => SetProperty(ref _isExpiredAcknowledged, value);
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
    }

    public void Pause()
    {
        _model.PausedRemaining = _model.Remaining;
        _model.StartedAtUtc = null;
        Refresh(null);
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
    }

    public void Reset()
    {
        _model.StartedAtUtc = DateTime.UtcNow;
        _model.PausedRemaining = null;
        _wasExpired = false;
        IsExpiredAcknowledged = false;
        Refresh(null);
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

    public void Acknowledge() => IsExpiredAcknowledged = true;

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
        OnPropertyChanged(nameof(DisplayLabel));
        OnPropertyChanged(nameof(IsVisibleOnList));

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

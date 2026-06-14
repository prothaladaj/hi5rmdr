using System.Collections.ObjectModel;
using System.Windows.Threading;
using Hi5Rmdr.Models;
using Hi5Rmdr.Services;

namespace Hi5Rmdr.ViewModels;

/// <summary>
/// Central ViewModel managing timers, settings, and the tick engine.
/// Single source of truth for all timer/phase state.
/// </summary>
public sealed class MainViewModel : ViewModelBase, IDisposable
{
    private static readonly string[] s_defaultColors =
        ["#6C63FF", "#FF6584", "#43E97B", "#F9A826", "#00D2FF", "#FF6B6B", "#A18CD1", "#38F9D7"];

    private readonly IPersistenceService _persistence;
    private readonly DispatcherTimer _tickTimer;
    private AppSettings _settings = new();
    private ServiceTimerViewModel? _mostUrgent;
    private bool _hasExpired;
    private int _colorIndex;
    private IReadOnlyList<PhaseConfig>? _sortedPhasesCache;

    // Inline add-timer fields
    private string _newName = string.Empty;
    private TimeSpan _newDuration = TimeSpan.FromHours(5);
    private bool _useTargetDateTime;
    private DateTime _targetDate = DateTime.Today;
    private TimeSpan _targetTime = DateTime.Now.TimeOfDay.Add(TimeSpan.FromHours(5));

    public MainViewModel(IPersistenceService persistence)
    {
        _persistence = persistence;
        Timers = [];

        AddServiceCommand = new RelayCommand(AddService, () => !string.IsNullOrWhiteSpace(NewName));
        RemoveServiceCommand = new RelayCommand(p => RemoveService(p as ServiceTimerViewModel));

        _tickTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromSeconds(1) };
        _tickTimer.Tick += OnTick;
        _tickTimer.Start();
    }

    /// <summary>Raised when any timer expires.</summary>
    public event EventHandler<ServiceTimerViewModel>? TimerExpired;

    // Global, mutable settings snapshot exposed for value-converter-free access from
    // ServiceTimerViewModel (e.g. ShowSeconds*, phase lookups). This is a service-locator
    // shortcut — convenient but it couples VMs to a static and is not test-friendly.
    // Consider injecting settings into ServiceTimerViewModel instead.
    public static AppSettings? GlobalSettings { get; private set; }

    // --- Collections ---
    public ObservableCollection<ServiceTimerViewModel> Timers { get; }
    public IEnumerable<ServiceTimerViewModel> ActiveTimers => Timers.Where(t => t.IsActive && t.IsVisibleOnList);

    // --- Settings ---
    public AppSettings Settings
    {
        get => _settings;
        set { if (SetProperty(ref _settings, value)) InvalidatePhaseCache(); }
    }

    public bool SoundEnabled
    {
        get => _settings.SoundEnabled;
        // Update the in-memory setting + the SoundService flag, then persist immediately
        // so the choice survives a restart even if the app is closed before the next autosave.
        set { _settings.SoundEnabled = value; SoundService.IsEnabled = value; OnPropertyChanged(); _ = SaveAsync(); }
    }

    // --- Most urgent timer (for widget display) ---
    public ServiceTimerViewModel? MostUrgent
    {
        get => _mostUrgent;
        private set => SetProperty(ref _mostUrgent, value);
    }

    public bool HasExpired
    {
        get => _hasExpired;
        private set => SetProperty(ref _hasExpired, value);
    }

    // --- Inline add-timer ---
    public string NewName
    {
        get => _newName;
        set => SetProperty(ref _newName, value);
    }

    public TimeSpan NewDuration
    {
        get => _newDuration;
        set => SetProperty(ref _newDuration, value);
    }

    public bool UseTargetDateTime
    {
        get => _useTargetDateTime;
        set => SetProperty(ref _useTargetDateTime, value);
    }

    public DateTime TargetDate
    {
        get => _targetDate;
        set => SetProperty(ref _targetDate, value);
    }

    public TimeSpan TargetTime
    {
        get => _targetTime;
        set => SetProperty(ref _targetTime, value);
    }

    // --- Commands ---
    public RelayCommand AddServiceCommand { get; }
    public RelayCommand RemoveServiceCommand { get; }

    /// <summary>
    /// Phases sorted ascending by threshold, used for per-tick phase resolution.
    /// Cached so the once-per-second tick doesn't re-sort and re-allocate; the cache is
    /// rebuilt lazily after <see cref="InvalidatePhaseCache"/> (called when settings are
    /// replaced or after the user edits phases in the Settings window).
    /// </summary>
    public IReadOnlyList<PhaseConfig> SortedPhases
    {
        get
        {
            if (_sortedPhasesCache is null)
                _sortedPhasesCache = _settings.Phases.OrderBy(p => p.RemainingThreshold).ToList();
            return _sortedPhasesCache;
        }
    }

    /// <summary>
    /// Drops the cached phase ordering so it is rebuilt on next access. Call after the
    /// phase list or any threshold changes (e.g. when the Settings window saves).
    /// </summary>
    public void InvalidatePhaseCache()
    {
        _sortedPhasesCache = null;
        OnPropertyChanged(nameof(SortedPhases));
    }

    // --- Lifecycle ---

    public async Task LoadAsync()
    {
        var models = await _persistence.LoadTimersAsync().ConfigureAwait(false);
        _settings = await _persistence.LoadSettingsAsync().ConfigureAwait(false);
        _sortedPhasesCache = null; // freshly loaded phases — drop any stale ordering
        GlobalSettings = _settings;
        SoundService.IsEnabled = _settings.SoundEnabled;

        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            Timers.Clear();
            foreach (var m in models.OrderBy(m => m.SortOrder))
            {
                var vm = WrapTimer(m);
                Timers.Add(vm);
            }
            _colorIndex = Timers.Count;
            UpdateMostUrgent();
            OnPropertyChanged(nameof(SoundEnabled));
        });
    }

    public async Task SaveAsync()
    {
        await _persistence.SaveTimersAsync(Timers.Select(t => t.ToModel())).ConfigureAwait(false);
        await _persistence.SaveSettingsAsync(_settings).ConfigureAwait(false);
    }

    public void Dispose()
    {
        _tickTimer.Stop();
        _tickTimer.Tick -= OnTick;
    }

    // --- Private ---

    private void AddService()
    {
        var name = NewName.Trim();
        if (string.IsNullOrEmpty(name)) return;

        var finalDuration = _newDuration;
        if (_useTargetDateTime)
        {
            var targetDt = _targetDate.Date + _targetTime;
            var diff = targetDt - DateTime.Now;
            if (diff <= TimeSpan.Zero) diff = TimeSpan.FromMinutes(1);
            finalDuration = diff;
        }

        var model = new ServiceTimer
        {
            ServiceName = name,
            Duration = finalDuration,
            // Target-date timers are one-shot; interval timers can be quick-restarted.
            IsInterval = !_useTargetDateTime,
            AccentColor = s_defaultColors[_colorIndex % s_defaultColors.Length],
            SortOrder = Timers.Count
        };

        var vm = WrapTimer(model);
        vm.Start();
        Timers.Add(vm);

        NewName = string.Empty;
        _colorIndex++;
        _ = SaveAsync();
    }

    private void RemoveService(ServiceTimerViewModel? timer)
    {
        if (timer is null) return;
        timer.Expired -= OnTimerExpired;
        timer.PersistRequested -= OnTimerPersistRequested;
        Timers.Remove(timer);
        for (var i = 0; i < Timers.Count; i++) Timers[i].ToModel().SortOrder = i;
        _ = SaveAsync();
    }

    private ServiceTimerViewModel WrapTimer(ServiceTimer model)
    {
        var vm = new ServiceTimerViewModel(model);
        vm.Expired += OnTimerExpired;
        // Persist immediately on user actions (acknowledge, restart, …) so they survive a restart.
        vm.PersistRequested += OnTimerPersistRequested;
        return vm;
    }

    private void OnTimerPersistRequested(object? sender, EventArgs e) => _ = SaveAsync();

    // Fires once per second on the UI dispatcher: recompute every timer, refresh the
    // widget's "most urgent" selection, and periodically persist state.
    private void OnTick(object? sender, EventArgs e)
    {
        CheckWeeklyRenewals();

        // SortedPhases allocates a new sorted list each access; hoisted here so the
        // per-timer loop reuses one instance.
        var phases = SortedPhases;
        foreach (var t in Timers) t.Refresh(phases);
        UpdateMostUrgent();
        // NOTE: do NOT raise ActiveTimers here — the widget list binds to the stable Timers
        // collection and hides rows per-item (IsShownInWidgetList), so it must not be rebuilt
        // every tick (that would steal focus from the inline time editor).

        // Cheap autosave roughly twice a minute. Fire-and-forget; writes are serialized
        // by the persistence service's semaphore.
        if (DateTime.UtcNow.Second % 30 == 0) _ = SaveAsync();
    }

    /// <summary>
    /// Resets timers flagged for weekly auto-renewal when their configured RenewDay
    /// has passed since the last renewal. Runs every tick (cheap, no-op for most timers).
    /// Timestamps are stored/compared in UTC for elapsed-time math, but the "which day
    /// of the week is it" decision is made in the user's LOCAL time so RenewDay means
    /// what the user expects regardless of their offset from UTC.
    /// </summary>
    private void CheckWeeklyRenewals()
    {
        var nowUtc = DateTime.UtcNow;
        var modified = false;

        foreach (var t in Timers)
        {
            // ToModel() returns the live backing model, so mutations below persist.
            var model = t.ToModel();
            if (!model.AutoRenewWeekly) continue;

            // First observation: seed the baseline without renewing.
            if (model.LastRenewedUtc == null)
            {
                model.LastRenewedUtc = nowUtc;
                modified = true;
                continue;
            }

            var timeSinceLast = nowUtc - model.LastRenewedUtc.Value;

            // More than a full week elapsed (e.g. app was closed): renew immediately.
            if (timeSinceLast.TotalDays >= 7)
            {
                DoRenew(t, nowUtc);
                modified = true;
                continue;
            }

            // Otherwise scan each day since the last renewal (in local time) looking for a
            // RenewDay we have not yet renewed for — catch-up if the app was offline a few days.
            var lastRenewedLocalDate = model.LastRenewedUtc.Value.ToLocalTime().Date;
            for (var d = 0; d < timeSinceLast.TotalDays; d++)
            {
                var pastDayLocal = nowUtc.ToLocalTime().AddDays(-d);
                if (pastDayLocal.DayOfWeek == model.RenewDay && pastDayLocal.Date != lastRenewedLocalDate)
                {
                    DoRenew(t, nowUtc);
                    modified = true;
                    break;
                }
            }
        }

        if (modified) _ = SaveAsync();
    }

    private static void DoRenew(ServiceTimerViewModel t, DateTime now)
    {
        var model = t.ToModel();
        t.Reset(); // This sets StartedAtUtc and PausedRemaining to null
        model.LastRenewedUtc = now;
    }

    private void UpdateMostUrgent()
    {
        var expired = Timers.FirstOrDefault(t => t.IsExpired && !t.IsExpiredAcknowledged);
        if (expired is not null)
        {
            MostUrgent = expired;
            HasExpired = true;
            return;
        }
        HasExpired = false;
        MostUrgent = Timers
            .Where(t => t.IsActive && !t.IsExpired)
            .OrderBy(t => t.Remaining)
            .FirstOrDefault();
    }

    private void OnTimerExpired(object? sender, EventArgs e)
    {
        if (sender is ServiceTimerViewModel vm)
        {
            SoundService.NotificationSound = Settings.NotificationSound;
            _ = SoundService.PlayExpiredAlert(vm.SoundRepeats); // fire-and-forget; errors handled inside
            TimerExpired?.Invoke(this, vm);
        }
    }
}

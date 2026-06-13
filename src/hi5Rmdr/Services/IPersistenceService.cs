namespace Hi5Rmdr.Services;

/// <summary>
/// Abstracts persistence of timer data and application settings.
/// </summary>
public interface IPersistenceService
{
    Task<List<Models.ServiceTimer>> LoadTimersAsync();
    Task SaveTimersAsync(IEnumerable<Models.ServiceTimer> timers);
    Task<Models.AppSettings> LoadSettingsAsync();
    Task SaveSettingsAsync(Models.AppSettings settings);
}

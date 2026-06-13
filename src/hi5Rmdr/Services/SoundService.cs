using System.Media;

using System.Threading.Tasks;

namespace Hi5Rmdr.Services;

/// <summary>
/// Plays system notification sounds for timer alerts.
/// Uses built-in <see cref="SystemSounds"/> — no external audio files needed.
/// </summary>
public static class SoundService
{
    private static bool s_enabled = true;

    /// <summary>Gets or sets whether sound alerts are enabled.</summary>
    public static bool IsEnabled
    {
        get => s_enabled;
        set => s_enabled = value;
    }

    public static string NotificationSound { get; set; } = "Exclamation";

    /// <summary>
    /// Plays an alert sound (optionally repeated) when a timer expires.
    /// Returns a Task so callers can fire-and-forget with `_ = ...`; any failure is
    /// swallowed here so a sound glitch can never bring the app down (unlike async void,
    /// whose exceptions are unobserved and can crash the process).
    /// </summary>
    public static async Task PlayExpiredAlert(int repeats)
    {
        if (!s_enabled) return;

        SystemSound sound = NotificationSound switch
        {
            "Asterisk" => SystemSounds.Asterisk,
            "Beep" => SystemSounds.Beep,
            "Hand" => SystemSounds.Hand,
            "Question" => SystemSounds.Question,
            _ => SystemSounds.Exclamation
        };

        try
        {
            for (int i = 0; i < repeats; i++)
            {
                sound.Play();
                await Task.Delay(1000).ConfigureAwait(false);
            }
        }
        catch
        {
            // Audio is best-effort; never let it crash the caller.
        }
    }

    /// <summary>Plays a subtle warning sound when entering warning state.</summary>
    public static void PlayWarningAlert()
    {
        if (s_enabled)
        {
            SystemSounds.Asterisk.Play();
        }
    }
}

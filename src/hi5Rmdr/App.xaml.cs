using System.Drawing;
using System.Windows;
using Hi5Rmdr.Services;
using Hi5Rmdr.ViewModels;
using Hi5Rmdr.Views;
using WinForms = System.Windows.Forms;

namespace Hi5Rmdr;

/// <summary>
/// Application entry point and composition root.
/// Manages tray icon, floating widget, and settings window lifecycle.
/// Zero external dependencies — all using built-in .NET 8 APIs.
/// </summary>
public partial class App : System.Windows.Application, IDisposable
{
    private WinForms.NotifyIcon? _trayIcon;
    private MainViewModel? _vm;
    private FloatingWidget? _widget;
    private JsonPersistenceService? _persistence;
    private System.Threading.Mutex? _instanceMutex;
    private bool _ownsMutex;
    private System.Threading.EventWaitHandle? _showEvent;
    private System.Threading.Thread? _eventThread;
    private bool _isRunning = true;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Single-instance guard: a named mutex shared across processes for this user.
        // If we are NOT the first instance, signal the running one (so it flashes the
        // widget) and exit immediately.
        bool createdNew;
        _instanceMutex = new System.Threading.Mutex(true, "hi5Rmdr_InstanceMutex", out createdNew);
        if (!createdNew)
        {
            try
            {
                // Cross-process "show yourself" ping to the primary instance.
                var evt = System.Threading.EventWaitHandle.OpenExisting("hi5Rmdr_ShowEvent");
                evt.Set();
            }
            catch { }
            System.Windows.Application.Current.Shutdown();
            // OnExit still runs after Shutdown(); _ownsMutex stays false here so the
            // ReleaseMutex() call there is skipped (a non-owner release would throw).
            return;
        }

        // We are the primary instance and hold the mutex; remember so OnExit can release it.
        _ownsMutex = true;

        // Background listener: blocks on the named event and, when pinged by a second
        // instance, marshals back to the UI thread to flash the existing widget.
        _showEvent = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, "hi5Rmdr_ShowEvent");
        _eventThread = new System.Threading.Thread(() =>
        {
            while (_isRunning)
            {
                if (_showEvent.WaitOne() && _isRunning)
                {
                    Dispatcher.Invoke(() => 
                    {
                        var widget = Windows.OfType<FloatingWidget>().FirstOrDefault();
                        widget?.FlashFromSecondInstance();
                    });
                }
            }
        }) { IsBackground = true };
        _eventThread.Start();

        var crashPath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "hi5rmdr", "crash_log.txt");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(crashPath)!);

        AppDomain.CurrentDomain.UnhandledException += (s, ev) => 
        {
            System.IO.File.WriteAllText(crashPath, ev.ExceptionObject?.ToString() ?? "AppDomain Crash.");
            System.Windows.MessageBox.Show(ev.ExceptionObject?.ToString() ?? "Unknown fatal error.", "hi5Rmdr Crash Report");
        };

        this.DispatcherUnhandledException += (s, ev) => 
        {
            System.IO.File.WriteAllText(crashPath, ev.Exception.ToString());
            System.Windows.MessageBox.Show(ev.Exception.ToString(), "hi5Rmdr UI Crash");
            ev.Handled = true;
        };

        _persistence = new JsonPersistenceService();
        _vm = new MainViewModel(_persistence);
        await _vm.LoadAsync();

        ChangeLanguage(_vm.Settings.Language);

        _widget = new FloatingWidget { DataContext = _vm };
        _widget.Show();

        SetupTrayIcon();
    }

    public static void ChangeLanguage(string lang)
    {
        var dict = new ResourceDictionary();
        try
        {
            dict.Source = string.Equals(lang, "pl", StringComparison.OrdinalIgnoreCase)
                ? new Uri("Resources/Strings/Strings.pl.xaml", UriKind.Relative)
                : new Uri("Resources/Strings/Strings.en.xaml", UriKind.Relative);
            
            // Remove old strings dictionary if exists
            var oldDict = System.Windows.Application.Current.Resources.MergedDictionaries.FirstOrDefault(d => d.Source != null && d.Source.OriginalString.Contains("Strings."));
            if (oldDict != null) System.Windows.Application.Current.Resources.MergedDictionaries.Remove(oldDict);
            
            System.Windows.Application.Current.Resources.MergedDictionaries.Add(dict);
        }
        catch { }
    }

    private void SetupTrayIcon()
    {
        try
        {
            SetupTrayIconCore();
        }
        catch (Exception ex)
        {
            // The tray icon is non-essential; never let a tray/icon failure prevent the
            // app (and the floating widget, which is already shown) from running.
            System.Diagnostics.Debug.WriteLine($"Tray setup failed: {ex}");
        }
    }

    private void SetupTrayIconCore()
    {
        _trayIcon = new WinForms.NotifyIcon
        {
            Text = "hi5Rmdr",
            Icon = CreateTrayIcon(),
            Visible = true
        };

        var menu = new WinForms.ContextMenuStrip();

        var showWidget = new WinForms.ToolStripMenuItem(System.Windows.Application.Current.Resources["TrayShowWidget"] as string ?? "Show Widget");
        showWidget.Click += (_, _) =>
        {
            if (_widget is not null)
            {
                _widget.Visibility = Visibility.Visible;
                _widget.Activate();
            }
        };
        showWidget.Font = new Font(showWidget.Font, System.Drawing.FontStyle.Bold);
        menu.Items.Add(showWidget);

        var findWidget = new WinForms.ToolStripMenuItem(System.Windows.Application.Current.Resources["TrayFindWidget"] as string ?? "Find Widget");
        findWidget.Click += (_, _) => _widget?.TriggerFindWidget();
        menu.Items.Add(findWidget);

        var settings = new WinForms.ToolStripMenuItem(System.Windows.Application.Current.Resources["TraySettings"] as string ?? "Settings");
        settings.Click += (_, _) => OpenSettings();
        menu.Items.Add(settings);

        menu.Items.Add(new WinForms.ToolStripSeparator());

        var exit = new WinForms.ToolStripMenuItem(System.Windows.Application.Current.Resources["TrayExit"] as string ?? "Exit");
        exit.Click += async (_, _) => await ShutdownAsync();
        menu.Items.Add(exit);

        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => OpenSettings();

        // Update tooltip and icon color with nearest timer
        if (_vm is not null)
        {
            _vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(MainViewModel.MostUrgent) || _trayIcon is null) return;
                try
                {
                    var u = _vm.MostUrgent;

                    var emptyText = System.Windows.Application.Current.Resources["TrayNoTimers"] as string ?? "hi5Rmdr — No active timers";
                    var text = u is not null
                        ? $"hi5Rmdr — {u.ServiceName}: {u.RemainingFormatted}"
                        : emptyText;
                    _trayIcon.Text = text.Length > 63 ? text[..63] : text;

                    // Update icon dynamically
                    var color = u?.CurrentPhase?.ForegroundColor ?? "#6C63FF";
                    var oldIcon = _trayIcon.Icon;
                    _trayIcon.Icon = CreateTrayIcon(color);
                    oldIcon?.Dispose();
                }
                catch (Exception ex)
                {
                    // Runs every time the urgent timer changes — must never crash the app.
                    System.Diagnostics.Debug.WriteLine($"Tray update failed: {ex}");
                }
            };
        }
    }

    private void OpenSettings()
    {
        foreach (Window w in Windows)
        {
            if (w is SettingsWindow sw) { sw.Activate(); return; }
        }
        new SettingsWindow { DataContext = _vm }.Show();
    }

    /// <summary>Shows a balloon notification from the tray icon.</summary>
    public void ShowBalloon(string title, string message)
    {
        _trayIcon?.ShowBalloonTip(5000, title, message, WinForms.ToolTipIcon.Warning);
    }

    /// <summary>
    /// Rebuilds the tray icon using the current phase color and settings (e.g. dot size).
    /// Called for live preview when the user drags the dot-size slider in Settings.
    /// </summary>
    public void RefreshTrayIcon()
    {
        if (_trayIcon is null) return;
        try
        {
            var color = _vm?.MostUrgent?.CurrentPhase?.ForegroundColor ?? "#6C63FF";
            var oldIcon = _trayIcon.Icon;
            _trayIcon.Icon = CreateTrayIcon(color);
            oldIcon?.Dispose();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"RefreshTrayIcon failed: {ex}");
        }
    }

    /// <summary>Live-preview hook for the Settings window: refresh both the tray icon and widget.</summary>
    public void RefreshLivePreview()
    {
        RefreshTrayIcon();
        _widget?.RefreshVisuals();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);

    // The app's own icon (icon.ico), loaded once and reused as the tray base layer.
    // Null if the resource can't be loaded — in that case we fall back to a plain disc.
    private static Bitmap? s_baseIconBitmap;

    /// <summary>Loads and caches the 32px app icon from the embedded icon.ico resource.</summary>
    private static Bitmap? GetBaseIconBitmap()
    {
        if (s_baseIconBitmap is not null) return s_baseIconBitmap;
        try
        {
            var res = System.Windows.Application.GetResourceStream(new Uri("icon.ico", UriKind.Relative));
            if (res is null) return null;
            using var stream = res.Stream;
            using var ico = new Icon(stream, new System.Drawing.Size(32, 32));
            s_baseIconBitmap = ico.ToBitmap();
        }
        catch
        {
            s_baseIconBitmap = null;
        }
        return s_baseIconBitmap;
    }

    /// <summary>
    /// Builds the tray icon: the app's own icon.ico with a phase-colored status dot drawn
    /// over its center, so branding and the "how urgent" color cue coexist.
    /// GetHicon() produces a native HICON that Icon.FromHandle does NOT own, so we clone it
    /// into a self-owning managed Icon and immediately destroy the raw handle — otherwise the
    /// HICON leaks on every color change (the icon is rebuilt as timers tick).
    /// </summary>
    private static Icon CreateTrayIcon(string hexColor = "#6C63FF")
    {
        const int canvas = 32;

        Color dotColor;
        try
        {
            var c = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hexColor);
            dotColor = Color.FromArgb(c.R, c.G, c.B);
        }
        catch (FormatException)
        {
            dotColor = Color.FromArgb(108, 99, 255);
        }

        try
        {
            using var bmp = new Bitmap(canvas, canvas);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;

            // Base layer: the real app icon (or a neutral disc if it failed to load).
            var baseBmp = GetBaseIconBitmap();
            if (baseBmp is not null)
            {
                g.DrawImage(baseBmp, 0, 0, canvas, canvas);
            }
            else
            {
                using var disc = new SolidBrush(Color.FromArgb(108, 99, 255));
                g.FillEllipse(disc, 1, 1, canvas - 2, canvas - 2);
            }

            // Status dot: centered, diameter taken from settings (clamped to keep it on-canvas).
            var dotDiameter = Math.Clamp(MainViewModel.GlobalSettings?.TrayDotSize ?? 16, 6, 28);
            var dotX = (canvas - dotDiameter) / 2f;
            var dotY = (canvas - dotDiameter) / 2f;

            // Thin contrasting ring so the dot stays visible on any icon background.
            using var ringPen = new System.Drawing.Pen(Color.FromArgb(220, 0, 0, 0), 1.5f);
            using var dotBrush = new SolidBrush(dotColor);
            g.FillEllipse(dotBrush, dotX, dotY, dotDiameter, dotDiameter);
            g.DrawEllipse(ringPen, dotX, dotY, dotDiameter, dotDiameter);

            var hicon = bmp.GetHicon();
            try
            {
                // Clone() yields an Icon that owns its own handle; its Dispose() will free it.
                using var unmanaged = Icon.FromHandle(hicon);
                return (Icon)unmanaged.Clone();
            }
            finally
            {
                DestroyIcon(hicon);
            }
        }
        catch
        {
            // Last-resort fallback so the tray always gets *some* icon.
            return (Icon)SystemIcons.Application.Clone();
        }
    }

    private async Task ShutdownAsync()
    {
        if (_vm is not null) { await _vm.SaveAsync(); _vm.Dispose(); }
        _persistence?.Dispose();
        if (_trayIcon is not null) { _trayIcon.Visible = false; _trayIcon.Dispose(); }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _isRunning = false;
        _showEvent?.Set();
        _eventThread?.Join(500);

        // Only the owning (primary) instance may release the mutex.
        if (_ownsMutex)
        {
            try { _instanceMutex?.ReleaseMutex(); }
            catch (System.Threading.SynchronizationLockException) { /* not owned — ignore */ }
        }

        Dispose();
        base.OnExit(e);
    }

    /// <summary>Releases the disposable resources the app owns (tray icon, VM, persistence, sync handles).</summary>
    public void Dispose()
    {
        _vm?.Dispose();
        _persistence?.Dispose();
        _trayIcon?.Dispose();
        _instanceMutex?.Dispose();
        _showEvent?.Dispose();
        GC.SuppressFinalize(this);
    }
}

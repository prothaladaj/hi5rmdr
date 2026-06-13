using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Hi5Rmdr.Models;
using Hi5Rmdr.ViewModels;
using WinForms = System.Windows.Forms;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Brushes = System.Windows.Media.Brushes;
using ComboBox = System.Windows.Controls.ComboBox;
using MessageBox = System.Windows.MessageBox;

namespace Hi5Rmdr.Views;

/// <summary>
/// Settings window for phase color editing and timer management.
/// Uses WinForms ColorDialog for color picking (zero extra deps).
/// </summary>
public partial class SettingsWindow : Window
{
    private const string RegistryKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "hi5Rmdr";

    public SettingsWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        RefreshPhaseColors();
        CheckAutoStartStatus();
    }

    private void CheckAutoStartStatus()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RegistryKeyPath, false);
            var value = key?.GetValue(AppName) as string;
            var currentPath = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
            
            AutoStartCheckBox.IsChecked = value == currentPath;
        }
        catch
        {
            // Ignore registry read errors
        }
    }

    private void OnAutoStartChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;

        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RegistryKeyPath, true);
            if (key is null) return;

            if (AutoStartCheckBox.IsChecked == true)
            {
                var path = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
                if (path is not null)
                {
                    key.SetValue(AppName, path);
                }
            }
            else
            {
                key.DeleteValue(AppName, false);
            }
        }
        catch (Exception ex)
        {
            // Localized message: look up the resource, fall back to English if missing.
            var res = System.Windows.Application.Current.Resources;
            var fmt = res["ErrAutoStart"] as string ?? "Failed to update startup settings: {0}";
            var title = res["ErrTitle"] as string ?? "Error";
            MessageBox.Show(
                string.Format(System.Globalization.CultureInfo.CurrentCulture, fmt, ex.Message),
                title, MessageBoxButton.OK, MessageBoxImage.Error);
            // Revert checkbox state
            AutoStartCheckBox.IsChecked = !AutoStartCheckBox.IsChecked;
        }
    }

    /// <summary>
    /// Opens the system color dialog when a color rectangle is clicked.
    /// Determines which property to update from the Tag ("fg" or "bg").
    /// </summary>
    private void OnColorBoxClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border border || border.DataContext is not PhaseConfig phase)
            return;

        var isFg = border.Tag?.ToString() == "fg";
        var currentHex = isFg ? phase.ForegroundColor : phase.BackgroundColor;

        using var dlg = new WinForms.ColorDialog
        {
            FullOpen = true,
            AnyColor = true
        };

        // Pre-select current color
        try
        {
            var c = (Color)ColorConverter.ConvertFromString(currentHex);
            dlg.Color = System.Drawing.Color.FromArgb(c.R, c.G, c.B);
        }
        catch (FormatException) { }

        if (dlg.ShowDialog() == WinForms.DialogResult.OK)
        {
            var hex = $"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}";
            if (isFg)
            {
                phase.ForegroundColor = hex;
            }
            else
            {
                phase.BackgroundColor = hex;
            }

            RefreshPhaseColors();

            // Live preview: update widget colors + tray icon immediately.
            (System.Windows.Application.Current as Hi5Rmdr.App)?.RefreshLivePreview();
        }
    }

    /// <summary>Updates all color preview rectangles in the phase list.</summary>
    private void RefreshPhaseColors()
    {
        var vm = DataContext as MainViewModel;
        if (vm is null) return;

        // Force ItemsControl to re-render color boxes
        PhaseList.ItemsSource = null;
        PhaseList.ItemsSource = vm.Settings.Phases;

        // Set color backgrounds after layout
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            ApplyColorBoxes(PhaseList);
        });
    }

    /// <summary>Live-preview the tray icon as the user drags the dot-size slider.</summary>
    private void OnTrayDotSizeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        (System.Windows.Application.Current as Hi5Rmdr.App)?.RefreshTrayIcon();
    }

    private void OnTestSound(object sender, RoutedEventArgs e)
    {
        var vm = DataContext as MainViewModel;
        string soundName = vm?.Settings.NotificationSound ?? "Exclamation";
        System.Media.SystemSound sysSound = soundName switch
        {
            "Asterisk" => System.Media.SystemSounds.Asterisk,
            "Beep" => System.Media.SystemSounds.Beep,
            "Hand" => System.Media.SystemSounds.Hand,
            "Question" => System.Media.SystemSounds.Question,
            _ => System.Media.SystemSounds.Exclamation
        };
        sysSound.Play();
    }

    private void OnPhaseListLoaded(object sender, RoutedEventArgs e)
    {
        ApplyColorBoxes(PhaseList);
    }

    private static void ApplyColorBoxes(ItemsControl itemsControl)
    {
        for (var i = 0; i < itemsControl.Items.Count; i++)
        {
            if (itemsControl.ItemContainerGenerator.ContainerFromIndex(i) is not ContentPresenter container)
                continue;

            container.ApplyTemplate();
            var phase = (PhaseConfig)itemsControl.Items[i];

            var fgBox = FindChild<Border>(container, "FgColorBox");
            var bgBox = FindChild<Border>(container, "BgColorBox");

            if (fgBox is not null)
            {
                try
                {
                    var c = (Color)ColorConverter.ConvertFromString(phase.ForegroundColor);
                    fgBox.Background = new SolidColorBrush(c);
                }
                catch (FormatException) { fgBox.Background = Brushes.White; }
            }

            if (bgBox is not null)
            {
                try
                {
                    var c = (Color)ColorConverter.ConvertFromString(phase.BackgroundColor);
                    bgBox.Background = new SolidColorBrush(c);
                }
                catch (FormatException) { bgBox.Background = Brushes.Gray; }
            }
        }
    }

    /// <summary>Finds a named child element in the visual tree.</summary>
    private static T? FindChild<T>(DependencyObject parent, string name) where T : FrameworkElement
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T t && t.Name == name)
                return t;

            var found = FindChild<T>(child, name);
            if (found is not null)
                return found;
        }
        return null;
    }

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (sender is ComboBox cb && cb.SelectedValue is string lang)
        {
            App.ChangeLanguage(lang);
        }
    }

    private async void OnSaveClose(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            // Phase thresholds may have been edited — drop the cached ordering so the
            // widget picks up the new sort on its next tick.
            vm.InvalidatePhaseCache();
            await vm.SaveAsync();
        }
        Close();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}

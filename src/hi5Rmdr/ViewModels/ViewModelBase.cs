using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Hi5Rmdr.ViewModels;

/// <summary>
/// Lightweight base class for ViewModels implementing <see cref="INotifyPropertyChanged"/>.
/// Replaces CommunityToolkit.Mvvm dependency with a minimal hand-rolled implementation.
/// </summary>
public abstract class ViewModelBase : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Raises <see cref="PropertyChanged"/> for the calling property.
    /// </summary>
    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    /// <summary>
    /// Sets the backing field and raises <see cref="PropertyChanged"/> if the value changed.
    /// Returns true if the value was updated.
    /// </summary>
    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }
}

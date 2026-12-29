using System.ComponentModel;

namespace DrivePrep;

/// <summary>Tells the window that something about it changed.</summary>
public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(""));

    protected void Set<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Changed();
    }
}

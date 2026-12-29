using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace FortniteCinematicSettings.Models;

public sealed class QualitySetting : INotifyPropertyChanged
{
    private int _value;
    private bool _isAvailable = true;
    private string? _resetHint;
    private string? _inactiveValue;

    public QualitySetting(string key, string name, string description, string section, int value)
    {
        Key = key;
        Name = name;
        Description = description;
        Section = section;
        _value = value;
    }

    public string Key { get; }
    public string Name { get; }
    public string Description { get; }
    public string Section { get; }
    public string? InactiveValue
    {
        get => _inactiveValue;
        set { if (_inactiveValue == value) return; _inactiveValue = value; OnPropertyChanged(); }
    }
    public string? ResetHint
    {
        get => _resetHint;
        set { if (_resetHint == value) return; _resetHint = value; OnPropertyChanged(); }
    }
    public bool IsAvailable
    {
        get => _isAvailable;
        set { if (_isAvailable == value) return; _isAvailable = value; OnPropertyChanged(); }
    }
    public IReadOnlyList<QualityOption> Options => Value is >= 0 and <= 5
        ? Services.SettingsCatalog.QualityOptions
        : [.. Services.SettingsCatalog.QualityOptions, new QualityOption(Value, "Current game value")];

    public int Value
    {
        get => _value;
        set
        {
            if (_value == value)
            {
                return;
            }

            bool updateOptions = value is < 0 or > 5 || _value is < 0 or > 5;
            _value = value;
            if (updateOptions) OnPropertyChanged(nameof(Options));
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

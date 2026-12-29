using System.ComponentModel;
using System.Runtime.CompilerServices;
using FortniteCinematicSettings.Services.Optimizer;

namespace FortniteCinematicSettings.Models;

public sealed class OptimizerOption(OptimizerAction action) : INotifyPropertyChanged
{
    private bool _selected = action.DefaultSelected;
    private string _preview = "Not scanned";
    public OptimizerAction Action { get; } = action;
    public bool IsSelected { get => _selected; set { if (_selected == value) return; _selected = value; Changed(); } }
    public string Preview { get => _preview; set { _preview = value; Changed(); } }
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}

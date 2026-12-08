using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace ApiCargo.ViewModels;

/// <summary>
/// 用于服务商编辑窗口的「模型勾选」项
/// </summary>
public class ModelOption : INotifyPropertyChanged
{
    private bool _isSelected;

    public string Name { get; set; } = "";

    public bool IsSelected
    {
        get => _isSelected;
        set { _isSelected = value; OnPropertyChanged(); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name ?? ""));
}

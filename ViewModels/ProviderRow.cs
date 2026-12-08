using System.ComponentModel;
using ApiCargo.Models;

namespace ApiCargo.ViewModels;

public class ProviderRow : INotifyPropertyChanged
{
    private bool _isEnabled;
    private string _healthLabel = string.Empty;
    private string _healthSummary = string.Empty;
    private string _healthBrushKey = "SecondaryTextBrush";
    private int _modelCount;

    public Provider Provider { get; }

    public string Id => Provider.Id;
    public string Name => Provider.Name;
    public string ApiBase => Provider.ApiBase ?? "";
    public string ModelsDisplay => string.Join(", ", Provider.Models);
    public bool IsEnabled { get => _isEnabled; set { _isEnabled = value; OnPropertyChanged(nameof(IsEnabled)); } }
    public string TodayCostDisplay { get; set; } = "0.00";
    public string HealthLabel { get => _healthLabel; set { _healthLabel = value; OnPropertyChanged(nameof(HealthLabel)); } }
    public string HealthSummary { get => _healthSummary; set { _healthSummary = value; OnPropertyChanged(nameof(HealthSummary)); } }
    public string HealthBrushKey { get => _healthBrushKey; set { _healthBrushKey = value; OnPropertyChanged(nameof(HealthBrushKey)); } }
    public int ModelCount { get => _modelCount; set { _modelCount = value; OnPropertyChanged(nameof(ModelCount)); } }

    public ProviderRow(Provider provider, decimal todayCost = 0)
    {
        Provider = provider;
        _isEnabled = provider.IsEnabled;
        TodayCostDisplay = todayCost.ToString("F2");
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

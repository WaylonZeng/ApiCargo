using System.Windows;
using ApiCargo.Models;
using ApiCargo.Resources;
using MessageBox = System.Windows.MessageBox;

namespace ApiCargo.Views;

public partial class SubKeyGenerateWindow : Window
{
    private readonly SubKeyWindowDependencies _deps;
    public string? GeneratedKey { get; private set; }
    public SubKey? GeneratedEntity { get; private set; }

    public SubKeyGenerateWindow() : this(SubKeyWindowDependencies.CreateRuntime())
    {
    }

    internal SubKeyGenerateWindow(SubKeyWindowDependencies dependencies)
    {
        _deps = dependencies;
        InitializeComponent();
        Title = LocalizedStrings.Instance.GenerateSubKey;
        Loaded += (_, _) =>
        {
            var providers = _deps.GetAllProviders();
            ProviderList.ItemsSource = providers;
        };
    }

    private void BtnGenerate_OnClick(object sender, RoutedEventArgs e)
    {
        var name = (TxtName.Text ?? "").Trim();
        if (string.IsNullOrEmpty(name))
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseEnterName, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var quotaText = TxtQuota.Text?.Trim();
        var quota = 0m;
        if (!string.IsNullOrEmpty(quotaText) && (!decimal.TryParse(quotaText, out quota) || quota < 0))
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseEnterQuota, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var dailyT = ParseTokenQuota(TxtDailyTokenQuota.Text?.Trim(), out var dailyErr);
        if (dailyErr != null) { MessageBox.Show(dailyErr, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        var monthlyT = ParseTokenQuota(TxtMonthlyTokenQuota.Text?.Trim(), out var monthlyErr);
        if (monthlyErr != null) { MessageBox.Show(monthlyErr, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning); return; }

        var selected = ProviderList.SelectedItems.Cast<Provider>().Select(p => p.Id).ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show(LocalizedStrings.Instance.PleaseSelectPlatform, LocalizedStrings.Instance.Tip, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var generated = _deps.GenerateSubKey(name, quota, dailyT, monthlyT, selected);
        GeneratedKey = generated.Key;
        GeneratedEntity = generated.Entity;
        DialogResult = true;
        Close();
    }

    private void BtnCancel_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private static long ParseTokenQuota(string? text, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(text)) return 0;
        if (!long.TryParse(text.Trim(), out var v) || v < 0) { error = LocalizedStrings.Instance.PleaseEnterQuota; return 0; }
        return v;
    }
}

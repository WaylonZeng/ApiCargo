using System.Reflection;
using System.Windows;
using ApiCargo.Resources;

namespace ApiCargo.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
        TxtVersion.Text = $"{LocalizedStrings.Instance.VersionLabel} {version}";
    }

    private void BtnOk_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }
}

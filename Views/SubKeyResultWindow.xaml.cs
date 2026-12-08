using System.Windows;
using ApiCargo.Resources;
using Clipboard = System.Windows.Clipboard;

namespace ApiCargo.Views;

public partial class SubKeyResultWindow : Window
{
    public SubKeyResultWindow(string fullKey)
    {
        InitializeComponent();
        TxtKey.Text = fullKey;
    }

    private void BtnCopy_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(TxtKey.Text);
            BtnCopy.Content = LocalizedStrings.Instance.Copied;
        }
        catch { }
    }

    private void BtnClose_OnClick(object sender, RoutedEventArgs e) => Close();
}

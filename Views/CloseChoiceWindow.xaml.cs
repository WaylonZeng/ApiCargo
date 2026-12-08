using System.Windows;
using System.Windows.Controls;
using ApiCargo.Resources;

namespace ApiCargo.Views;

public partial class CloseChoiceWindow : Window
{
    public bool ChosenExit => RadioExit?.IsChecked == true;
    public bool ChosenMinimizeToTray => RadioMinimize?.IsChecked == true;
    public bool DontAskAgain => ChkDontAsk?.IsChecked == true;

    public CloseChoiceWindow()
    {
        InitializeComponent();
    }

    private void BtnOk_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void BtnCancel_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}

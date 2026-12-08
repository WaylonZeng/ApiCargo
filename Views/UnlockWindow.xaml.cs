using System.Windows;
using System.Windows.Controls;

namespace ApiCargo.Views;

public partial class UnlockWindow : Window
{
    public string? EnteredPassword { get; private set; }

    public UnlockWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => TxtPassword.Focus();
    }

    private void TxtPassword_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is PasswordBox pb)
            EnteredPassword = pb.Password;
    }

    private void BtnOk_OnClick(object sender, RoutedEventArgs e)
    {
        EnteredPassword = TxtPassword.Password;
        DialogResult = true;
        Close();
    }

    private void BtnCancel_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}

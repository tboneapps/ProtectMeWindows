using System.Windows;
using System.Windows.Input;

namespace ProtectMe.App;

public partial class ChooseUnlockKeyDialog : Window
{
    public string? SelectedMethod { get; private set; } // "scan" | "password"

    public ChooseUnlockKeyDialog()
    {
        InitializeComponent();
    }

    private void Scan_Click(object sender, MouseButtonEventArgs e)
    {
        SelectedMethod = "scan";
        DialogResult = true;
        Close();
    }

    private void Password_Click(object sender, MouseButtonEventArgs e)
    {
        SelectedMethod = "password";
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}

using System.Windows;

namespace ProtectMe.App;

public partial class ProtectedPopup : Window
{
    public ProtectedPopup()
    {
        InitializeComponent();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}

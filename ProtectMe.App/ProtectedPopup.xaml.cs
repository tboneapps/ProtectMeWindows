using System.Windows;

namespace ProtectMe.App;

public partial class ProtectedPopup : Window
{
    public ProtectedPopup()
    {
        InitializeComponent();
    }

    public ProtectedPopup(string blockedAppName)
    {
        InitializeComponent();
        Title = "App Blocked — ProtectMe";
        EyebrowText.Text = "P R O T E C T M E   ·   A P P   B L O C K E D";
        SubtitleText.Text = $"{blockedAppName} is currently blocked while Protection is ON.";
        ActionBtn.Content = "OK";
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}

using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace ProtectMe.App;

public partial class GoldAgreeDialog : Window
{
    private bool _agreed;

    public GoldAgreeDialog(string title, string body, string actionLabel)
    {
        InitializeComponent();
        TitleText.Text = title;
        BodyText.Text = body;
        ConfirmBtn.Content = actionLabel;
    }

    private void AgreeRow_Click(object sender, MouseButtonEventArgs e)
    {
        _agreed = !_agreed;
        TickMark.Visibility = _agreed ? Visibility.Visible : Visibility.Collapsed;
        TickBox.Background = _agreed
            ? (Brush)FindResource("GoldGradientBrush")
            : new SolidColorBrush(Color.FromRgb(18, 18, 18));
        AgreeRow.BorderBrush = _agreed
            ? (Brush)FindResource("GoldBrush")
            : new SolidColorBrush(Color.FromRgb(51, 45, 31));
        ConfirmBtn.IsEnabled = _agreed;
        ConfirmBtn.Opacity = _agreed ? 1.0 : 0.38;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (!_agreed) return;
        DialogResult = true;
        Close();
    }
}

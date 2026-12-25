using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ProtectMe.Core;

namespace ProtectMe.App;

public partial class MainWindow : Window
{
    private ProtectConfig _config = new();
    private bool _serviceRunning;
    private readonly DispatcherTimer _refreshTimer;

    // Animated Hold-to-Protect Pill State
    private readonly DispatcherTimer _holdTimer;
    private double _holdProgress;
    private bool _isHolding;
    private const double HoldDurationSeconds = 1.4;

    private readonly BitmapSource _goldLogo;
    private readonly BitmapSource _grayLogo;
    private readonly BitmapSource _safeBrowsingGold;
    private readonly BitmapSource _safeBrowsingGray;
    private readonly BitmapSource _blockImagesGold;
    private readonly BitmapSource _blockImagesGray;
    private bool _auraAnimating;
    private DateTime _lastNotifiedBlockUtc = DateTime.UtcNow;
    private bool _showingBlockPopup;
    private readonly Dictionary<string, DateTime> _dismissedDomains = new(StringComparer.OrdinalIgnoreCase);
    private string _pendingUpdateUrl = string.Empty;
    private bool _isPinMode;
    private bool _showPasswords;
    private bool _syncingPw;
    private string _pinBuffer = string.Empty;
    private string _pinFirstEntry = string.Empty;

    public MainWindow()
    {
        InitializeComponent();

        _goldLogo = new BitmapImage(new Uri("pack://application:,,,/Assets/Images/protectme_icon.png"));
        _grayLogo = new FormatConvertedBitmap(_goldLogo, PixelFormats.Gray8, null, 0);

        _safeBrowsingGold = new BitmapImage(new Uri("pack://application:,,,/Assets/Images/tb_safe_browsing.png"));
        _safeBrowsingGray = new FormatConvertedBitmap(_safeBrowsingGold, PixelFormats.Gray8, null, 0);
        _blockImagesGold = new BitmapImage(new Uri("pack://application:,,,/Assets/Images/tb_block_images.png"));
        _blockImagesGray = new FormatConvertedBitmap(_blockImagesGold, PixelFormats.Gray8, null, 0);

        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _refreshTimer.Tick += async (_, _) => await RefreshStateAsync();

        _holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _holdTimer.Tick += HoldTimer_Tick;

        // Paint saved state immediately before first frame so PROTECTED never flickers as UNPROTECTED
        _config = ConfigStore.Load();
        BindUi();

        Loaded += async (_, _) =>
        {
            await RefreshStateAsync();
            if (!_serviceRunning)
            {
                var permWin = new PermissionsWindow { Owner = this };
                permWin.ShowDialog();
                await RefreshStateAsync();
            }
            string strictFlag = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ProtectMe", "strict_shown.flag");
            if (!System.IO.File.Exists(strictFlag) && !_config.StrictPopupShown && !_config.HasPassword)
            {
                new StrictByDesignDialog { Owner = this }.ShowDialog();
                try
                {
                    System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(strictFlag)!);
                    System.IO.File.WriteAllText(strictFlag, "1");
                }
                catch { }
                _config.StrictPopupShown = true;
                await PushConfigAsync();
            }
            _refreshTimer.Start();
            _ = CheckForAppUpdateAsync();

            var updateTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            updateTimer.Tick += (_, _) =>
            {
                if (IsVisible && UpdateBanner.Visibility != Visibility.Visible)
                    _ = CheckForAppUpdateAsync();
            };
            updateTimer.Start();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && UpdateBanner.Visibility != Visibility.Visible && (DateTime.UtcNow - _lastUpdateCheckUtc).TotalSeconds >= 30)
                _ = CheckForAppUpdateAsync();
        };
    }

    private DateTime _lastUpdateCheckUtc = DateTime.MinValue;

    private async Task CheckForAppUpdateAsync()
    {
        _lastUpdateCheckUtc = DateTime.UtcNow;
        var (available, latestVer, url) = await UpdateService.CheckForUpdateAsync();
        if (available)
        {
            _pendingUpdateUrl = url;
            UpdateBannerText.Text = $"Update v{latestVer} is ready";
            UpdateBanner.Visibility = Visibility.Visible;
        }
    }

    private async void UpdateNowBtn_Click(object sender, RoutedEventArgs e)
    {
        UpdateNowBtn.IsEnabled = false;
        UpdateNowBtn.Content = "Checking...";
        UpdateProgressBar.Visibility = Visibility.Visible;
        UpdateProgressText.Visibility = Visibility.Visible;
        UpdateProgressText.Text = "Fetching latest release...";

        // Always re-fetch the latest release URL right before downloading so a deleted older release never causes a 404!
        var (available, latestVer, freshUrl) = await UpdateService.CheckForUpdateAsync();
        if (available && !string.IsNullOrWhiteSpace(freshUrl))
        {
            _pendingUpdateUrl = freshUrl;
            UpdateBannerText.Text = $"Update v{latestVer} is ready";
        }
        if (string.IsNullOrWhiteSpace(_pendingUpdateUrl))
        {
            UpdateNowBtn.Content = "Update Now";
            UpdateNowBtn.IsEnabled = true;
            UpdateProgressBar.Visibility = Visibility.Collapsed;
            UpdateProgressText.Visibility = Visibility.Collapsed;
            return;
        }
        UpdateNowBtn.Content = "Downloading...";

        var progress = new Progress<(long Downloaded, long Total)>(p =>
        {
            double dlMb = p.Downloaded / (1024.0 * 1024.0);
            if (p.Total > 0)
            {
                double totalMb = p.Total / (1024.0 * 1024.0);
                double leftMb = Math.Max(0, totalMb - dlMb);
                double pct = (p.Downloaded * 100.0) / p.Total;
                UpdateProgressBar.Value = pct;
                UpdateProgressText.Text = pct >= 99.5
                    ? "Installing update..."
                    : $"{dlMb:F1} MB / {totalMb:F1} MB ({pct:F0}%) · {leftMb:F1} MB left";
                if (pct >= 99.5) UpdateNowBtn.Content = "Installing...";
            }
            else
            {
                UpdateProgressText.Text = $"{dlMb:F1} MB downloaded...";
            }
        });

        bool ok = await UpdateService.DownloadAndLaunchInstallerAsync(_pendingUpdateUrl, progress);
        if (ok)
        {
            Application.Current.Shutdown();
        }
        else
        {
            UpdateNowBtn.Content = "Update Now";
            UpdateNowBtn.IsEnabled = true;
            UpdateProgressBar.Visibility = Visibility.Collapsed;
            UpdateProgressText.Visibility = Visibility.Collapsed;
            MessageBox.Show("Could not download update. Check your internet connection.", "ProtectMe", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task RefreshStateAsync()
    {
        var resp = await PipeClient.SendAsync(new PipeRequest { Action = "get_config" });
        if (resp is { Success: true, Config: not null })
        {
            _config = resp.Config;
            _serviceRunning = true;
        }
        else
        {
            _config = ConfigStore.Load();
            _serviceRunning = false;
        }

        _config.BlockedApps = InstalledAppScanner.ScanInstalledApps(_config.BlockedApps);
        _config.OfflineApps = InstalledAppScanner.ScanInstalledApps(_config.OfflineApps);

        BindUi();
        CheckForNewBlockedSitePopup();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder text, int count);

    private static string GetForegroundBrowserTitle()
    {
        try
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return string.Empty;
            GetWindowThreadProcessId(hwnd, out uint pid);
            using var proc = System.Diagnostics.Process.GetProcessById((int)pid);
            string name = proc.ProcessName.ToLowerInvariant();
            // Floating popup fallback is ONLY for browsers without ProtectMe Companion extension (Firefox, LibreWolf, Waterfox).
            // Chromium browsers (Brave, Chrome, Edge, Opera, Vivaldi) use the in-tab ProtectMe Companion block screen.
            if (name is not ("firefox" or "librewolf" or "waterfox"))
                return string.Empty;

            var sb = new System.Text.StringBuilder(512);
            GetWindowText(hwnd, sb, sb.Capacity);
            return sb.ToString();
        }
        catch
        {
            return string.Empty;
        }
    }

    private static bool IsBackgroundApiOrCdn(string domain)
    {
        string d = domain.ToLowerInvariant();
        // Ignore deep API/internal subdomains (e.g. foo-pa.clients6.google.com)
        if (d.Count(c => c == '.') >= 3) return true;
        if (d.Length > 34) return true;

        string[] noisy =
        {
            "googleapis.com", "gstatic.com", "googleusercontent.com", "doubleclick.net",
            "googlesyndication.com", "googleadservices.com", "googletagmanager.com",
            "google-analytics.com", "googlevideo.com", "ytimg.com", "mm.bing.net",
            "th.bing.com", "msftconnecttest.com", "windowsupdate.com", "microsoft.com",
            "brave.com", "bravesoftware.com", "cloudfront.net", "akamaized.net",
            "fastly.net", "cdn", "telemetry", "analytics", "metrics", "api.",
            "clients", "-pa.", "safebrowsing", "ocsp.", "crl.", "pki.", "accounts.google.com",
            "static.", "assets.", "sentry.", "beacon", "push."
        };
        return noisy.Any(n => d.Contains(n, StringComparison.OrdinalIgnoreCase));
    }

    private async void CheckForNewBlockedSitePopup()
    {
        if (_showingBlockPopup || !_config.IsProtectionLocked) return;

        // 1. Check if a blocked App was just launched -> show "App Blocked — You Are Protected" popup (works from Desktop/Start Menu too!)
        var appBlock = _config.RecentBlocked.FirstOrDefault(e =>
            e.Kind == "App" &&
            e.TimestampUtc > _lastNotifiedBlockUtc &&
            (!_dismissedDomains.TryGetValue("app:" + e.Target, out var aUntil) || aUntil <= DateTime.UtcNow));
        if (appBlock != null)
        {
            _lastNotifiedBlockUtc = appBlock.TimestampUtc;
            _showingBlockPopup = true;
            try
            {
                new ProtectedPopup(appBlock.Target).ShowDialog();
                _dismissedDomains["app:" + appBlock.Target] = DateTime.UtcNow.AddSeconds(5);
            }
            finally
            {
                _lastNotifiedBlockUtc = DateTime.UtcNow;
                _showingBlockPopup = false;
            }
            return;
        }

        if (!_config.WhitelistOnlyWebsites || _config.SafeBrowsingEnabled) return;
        string browserTitle = GetForegroundBrowserTitle();
        if (string.IsNullOrEmpty(browserTitle)) return;

        // Check if Pornography Blocker intercepted a site in a non-extension browser -> show "You Are Protected" popup (no whitelist option!)
        var pornBlock = _config.RecentBlocked.FirstOrDefault(e =>
            e.Kind == "Porn" &&
            e.TimestampUtc > _lastNotifiedBlockUtc &&
            (!_dismissedDomains.TryGetValue(e.Domain, out var pUntil) || pUntil <= DateTime.UtcNow));
        if (pornBlock != null)
        {
            _lastNotifiedBlockUtc = pornBlock.TimestampUtc;
            _showingBlockPopup = true;
            try
            {
                new ProtectedPopup().ShowDialog();
                _dismissedDomains[pornBlock.Domain] = DateTime.UtcNow.AddMinutes(5);
            }
            finally
            {
                _lastNotifiedBlockUtc = DateTime.UtcNow;
                _showingBlockPopup = false;
            }
            return;
        }

        // Filter out background APIs/CDNs and already-whitelisted/dismissed domains FIRST so they never shadow the real site!
        var newest = _config.RecentBlocked.FirstOrDefault(e =>
            e.Kind == "Website" &&
            e.TimestampUtc > _lastNotifiedBlockUtc &&
            !IsBackgroundApiOrCdn(e.Domain) &&
            !SecurityHelper.IsUrlWhitelisted(e.Target, e.Domain, _config.WebsiteWhitelist) &&
            (!_dismissedDomains.TryGetValue(e.Domain, out var until) || until <= DateTime.UtcNow));
        if (newest == null) return;

        _lastNotifiedBlockUtc = newest.TimestampUtc;

        // Match if the active browser tab title shows the domain, its brand name, or a loading/blocked tab
        string brand = newest.Domain.Split('.')[0];
        bool titleMatches = browserTitle.Contains(newest.Domain, StringComparison.OrdinalIgnoreCase)
            || (brand.Length >= 3 && browserTitle.Contains(brand, StringComparison.OrdinalIgnoreCase))
            || browserTitle.Contains("New Tab", StringComparison.OrdinalIgnoreCase)
            || browserTitle.Contains("Untitled", StringComparison.OrdinalIgnoreCase)
            || browserTitle.Contains("can't be reached", StringComparison.OrdinalIgnoreCase)
            || browserTitle.Contains("blocked", StringComparison.OrdinalIgnoreCase);
        if (!titleMatches) return;

        _showingBlockPopup = true;
        try
        {
            var popup = new SiteBlockedPopup(newest.Domain);
            if (popup.ShowDialog() == true && popup.SelectedScope.HasValue)
            {
                string val = popup.SelectedScope.Value == WhitelistScope.WholeWebsite ? newest.Domain : newest.Target;
                await AddWhitelistItemAsync(val, popup.SelectedScope.Value);
                _dismissedDomains[newest.Domain] = DateTime.UtcNow.AddMinutes(10);
            }
            else
            {
                // Silence this domain for 10 minutes once dismissed
                _dismissedDomains[newest.Domain] = DateTime.UtcNow.AddMinutes(10);
            }
        }
        finally
        {
            // Discard any queued browser retries that arrived while the popup was open
            _lastNotifiedBlockUtc = DateTime.UtcNow;
            _showingBlockPopup = false;
        }
    }

    private void BindUi()
    {
        bool locked = _config.IsProtectionLocked;

        CenterLogoImage.Source = locked ? _goldLogo : _grayLogo;
        HoldHintTitle.Text = locked ? "P R O T E C T E D" : "U N P R O T E C T E D";
        HoldHintTitle.Foreground = (Brush)FindResource(locked ? "TitleGradientBrush" : "MutedBrush");
        HoldHintSubtitle.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
        HoldPillButton.Visibility = locked ? Visibility.Collapsed : Visibility.Visible;
        HomeUnlocksWithPanel.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
        if (locked)
        {
            HomeKeyBadgesStack.Children.Clear();
            var activeBadges = new List<(string Icon, string Label)>();
            if (_config.HasActivePasswordMethod) activeBadges.Add(("🔒", "Password"));
            if (_config.QrUnlockEnabled && _config.UnlockKeys.Any(k => k.Type == "QR")) activeBadges.Add(("▦", "QR Code"));
            if (_config.BarcodeUnlockEnabled && _config.UnlockKeys.Any(k => k.Type == "Barcode")) activeBadges.Add(("║█║", "Barcode"));

            if (activeBadges.Count == 0)
            {
                HomeUnlocksWithLabel.Visibility = Visibility.Collapsed;
                HomeKeyBadgesStack.Visibility = Visibility.Collapsed;
                HomeNoKeyHintPanel.Visibility = Visibility.Visible;
            }
            else
            {
                HomeUnlocksWithLabel.Visibility = Visibility.Visible;
                HomeKeyBadgesStack.Visibility = Visibility.Visible;
                HomeNoKeyHintPanel.Visibility = Visibility.Collapsed;
                double[] widths = { 168, 150, 132 };
                for (int i = 0; i < activeBadges.Count; i++)
                {
                    var b = activeBadges[i];
                    var pill = new Border
                    {
                        Width = i < widths.Length ? widths[i] : 132,
                        CornerRadius = new CornerRadius(14),
                        Background = new SolidColorBrush(Color.FromRgb(26, 22, 13)),
                        BorderBrush = (Brush)FindResource("GoldBrush"),
                        BorderThickness = new Thickness(1),
                        Padding = new Thickness(12, 7, 12, 7),
                        Margin = new Thickness(0, 0, 0, 8)
                    };
                    var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
                    sp.Children.Add(new TextBlock { Text = b.Icon + "  ", Foreground = (Brush)FindResource("GoldLightBrush"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
                    sp.Children.Add(new TextBlock { Text = b.Label, Foreground = (Brush)FindResource("InkBrush"), FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
                    pill.Child = sp;
                    HomeKeyBadgesStack.Children.Add(pill);
                }
            }
        }
        if (!locked && !_isHolding)
        {
            HoldPillFill.Width = 0;
            HoldPillText.Foreground = (Brush)FindResource("GoldLightBrush");
        }

        if (locked)
        {
            StartAuraAnimation();
        }
        else
        {
            StopAuraAnimation();
        }

        ServiceWarningCard.Visibility = _serviceRunning ? Visibility.Collapsed : Visibility.Visible;

        HomeWebsiteProtectionCheck.IsChecked = _config.WhitelistOnlyWebsites;
        HomeWebsiteProtectionCard.BorderBrush = (Brush)FindResource(_config.WhitelistOnlyWebsites ? "GoldBrush" : "CardBorderBrush");
        bool trialExpiredLocked = _config.TrialStartedUtc.HasValue && !LicenseService.HasWebsitesAccess(_config);
        HomeWebsiteLockIcon.Visibility = trialExpiredLocked ? Visibility.Visible : Visibility.Collapsed;
        BindTboneWebsiteCards();

        int trialLeft = LicenseService.GetTrialDaysRemaining(_config);
        if (_config.IsPremiumActive)
        {
            TrialBannerText.Text = "★  Websites Pro Active";
            TrialBannerBtn.Content = "Deactivate PC";
        }
        else
        {
            TrialBannerText.Text = trialLeft > 0
                ? $"7-Day Free Trial · {trialLeft} {(trialLeft == 1 ? "day" : "days")} left"
                : "7-Day Free Trial Ended";
            TrialBannerBtn.Content = "Upgrade / Key";
        }

        var wholeSites = _config.WebsiteWhitelist.Where(w => w.Scope == WhitelistScope.WholeWebsite).ToList();
        var specificPages = _config.WebsiteWhitelist.Where(w => w.Scope == WhitelistScope.SpecificWebpage).ToList();
        WhitelistSitesCountText.Text = $"{wholeSites.Count} {(wholeSites.Count == 1 ? "site" : "sites")}";
        WhitelistPagesCountText.Text = $"{specificPages.Count} {(specificPages.Count == 1 ? "page" : "pages")}";

        WhitelistWebsitesControl.ItemsSource = null;
        WhitelistWebsitesControl.ItemsSource = wholeSites;
        WhitelistPagesControl.ItemsSource = null;
        WhitelistPagesControl.ItemsSource = specificPages;

        // Multi-Key Vault UI (Matches Android ProtectMe KeysTab.kt)
        int pwCount = _config.UnlockKeys.Count(k => k.Type == "Password") + (!string.IsNullOrWhiteSpace(_config.PasswordHash) && !_config.UnlockKeys.Any(k => k.Type == "Password") ? 1 : 0);
        int qrCount = _config.UnlockKeys.Count(k => k.Type == "QR");
        int barCount = _config.UnlockKeys.Count(k => k.Type == "Barcode");

        KeyCountPasswordText.Text = pwCount == 0 ? "None saved" : $"{pwCount} saved";
        KeyCountQrText.Text = qrCount == 0 ? "None saved" : $"{qrCount} saved";
        KeyCountBarcodeText.Text = barCount == 0 ? "None saved" : $"{barCount} saved";

        bool pwActive = _config.PasswordUnlockEnabled && pwCount > 0;
        bool qrActive = _config.QrUnlockEnabled && qrCount > 0;
        bool barActive = _config.BarcodeUnlockEnabled && barCount > 0;

        MethodPasswordToggle.IsChecked = pwActive;
        MethodQrToggle.IsChecked = qrActive;
        MethodBarcodeToggle.IsChecked = barActive;

        MethodPasswordStateText.Text = pwActive ? "ON" : "OFF";
        MethodPasswordStateText.Foreground = (Brush)FindResource(pwActive ? "GoldBrush" : "MutedBrush");
        MethodQrStateText.Text = qrActive ? "ON" : "OFF";
        MethodQrStateText.Foreground = (Brush)FindResource(qrActive ? "GoldBrush" : "MutedBrush");
        MethodBarcodeStateText.Text = barActive ? "ON" : "OFF";
        MethodBarcodeStateText.Foreground = (Brush)FindResource(barActive ? "GoldBrush" : "MutedBrush");

        KeyCardPassword.BorderBrush = (Brush)FindResource(pwActive ? "GoldBrush" : "CardBorderBrush");
        KeyCardQr.BorderBrush = (Brush)FindResource(qrActive ? "GoldBrush" : "CardBorderBrush");
        KeyCardBarcode.BorderBrush = (Brush)FindResource(barActive ? "GoldBrush" : "CardBorderBrush");

        PasswordStatusPillText.Text = locked ? "KEYS LOCKED" : "KEYS READY";
        PasswordStatusPillText.Foreground = (Brush)FindResource("GoldLightBrush");
        KeysCrestIcon.Source = new BitmapImage(new Uri(locked
            ? "pack://application:,,,/Assets/Images/ic_key_password_3d.png"
            : "pack://application:,,,/Assets/Images/ic_key_unlocked_3d.png"));
        KeysGoldAmbience.SetActive(locked);
        KeysVaultUnlockBtn.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
        PasswordStatusText.Text = locked
            ? "Keys are locked while protection is on. Turn protection off to change them."
            : "Choose which keys can turn off protection";

        bool inEditPassword = _editingPassword && !locked;
        bool inKeyList = !inEditPassword && _activeKeyListType != null;
        KeysVaultHub.Visibility = (!inEditPassword && !inKeyList) ? Visibility.Visible : Visibility.Collapsed;
        KeyListSubView.Visibility = inKeyList ? Visibility.Visible : Visibility.Collapsed;
        PasswordEditCard.Visibility = inEditPassword ? Visibility.Visible : Visibility.Collapsed;
        CancelChangePwBtn.Visibility = inEditPassword ? Visibility.Visible : Visibility.Collapsed;
        CurrentPwPanel.Visibility = Visibility.Collapsed;
        if (inKeyList) BindKeyListSubView();
        PasswordStatusText.Text = _config.HasPassword
            ? "Active — required to unlock or uninstall."
            : "Set a password or PIN below.";
        SavePasswordBtn.Content = _config.HasPassword
            ? (_isPinMode ? "Update PIN" : "Update Password")
            : (_isPinMode ? "Save PIN" : "Save Password");

        BindBlockedAppsGrid();
        BindOfflineAppsGrid();

        int blockedCount = _config.BlockedApps.Count(a => a.IsEnabled);
        int offlineCount = _config.OfflineApps.Count(a => a.IsEnabled);
        BlockedAppsCountText.Text = $"{blockedCount} {(blockedCount == 1 ? "app" : "apps")}";
        OfflineAppsCountText.Text = $"{offlineCount} {(offlineCount == 1 ? "app" : "apps")}";

        BindScheduleUi();
        BlockNewAppsToggle.IsChecked = _config.BlockNewInstalledApps;
    }

    private void StartAuraAnimation()
    {
        if (_auraAnimating) return;
        _auraAnimating = true;

        var opacityAnim = new DoubleAnimation(0.55, 1.0, TimeSpan.FromSeconds(1.8))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        };
        var scaleAnim = new DoubleAnimation(0.96, 1.08, TimeSpan.FromSeconds(1.8))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        };

        GoldAuraEllipse.BeginAnimation(OpacityProperty, opacityAnim);
        GoldAuraScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
        GoldAuraScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
        HomeGoldAmbience.SetActive(true);

        // Exact Android LockButton animations: warm gold shadow + gentle float + 5s liquid-gold diagonal shine + expanding gold ring pulse
        LogoTileShadow.Opacity = 0.55;

        var floatAnim = new DoubleAnimation(-5, 5, TimeSpan.FromSeconds(2.6))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        LogoTileFloat.BeginAnimation(TranslateTransform.YProperty, floatAnim);

        LogoShineRect.Opacity = 1.0;
        var shineAnim = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
        shineAnim.KeyFrames.Add(new DiscreteDoubleKeyFrame(-190, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        shineAnim.KeyFrames.Add(new DiscreteDoubleKeyFrame(-190, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3.3))));
        shineAnim.KeyFrames.Add(new LinearDoubleKeyFrame(220, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(4.6))));
        shineAnim.KeyFrames.Add(new DiscreteDoubleKeyFrame(-190, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(5.0))));
        LogoShineTranslate.BeginAnimation(TranslateTransform.XProperty, shineAnim);

        var ringScaleAnim = new DoubleAnimation(1.0, 1.26, TimeSpan.FromMilliseconds(900))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        var ringOpacityAnim = new DoubleAnimation(0.95, 0.0, TimeSpan.FromMilliseconds(900));
        LogoPulseRingScale.BeginAnimation(ScaleTransform.ScaleXProperty, ringScaleAnim);
        LogoPulseRingScale.BeginAnimation(ScaleTransform.ScaleYProperty, ringScaleAnim);
        LogoPulseRing.BeginAnimation(OpacityProperty, ringOpacityAnim);
    }

    private void StopAuraAnimation()
    {
        if (!_auraAnimating) return;
        _auraAnimating = false;
        GoldAuraEllipse.BeginAnimation(OpacityProperty, null);
        GoldAuraScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        GoldAuraScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        GoldAuraEllipse.Opacity = 0;
        HomeGoldAmbience.SetActive(false);

        LogoTileShadow.Opacity = 0;
        LogoTileFloat.BeginAnimation(TranslateTransform.YProperty, null);
        LogoTileFloat.Y = 0;
        LogoShineTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        LogoShineRect.Opacity = 0;
        LogoPulseRing.BeginAnimation(OpacityProperty, null);
        LogoPulseRing.Opacity = 0;
    }

    // ---- Tap the Logo when PROTECTED to show Master Password popup ----
    private async void LogoTile_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_config.IsProtectionLocked) return;

        LogoTileScale.ScaleX = 0.94;
        LogoTileScale.ScaleY = 0.94;
        await UnlockProtectionAsync();
        LogoTileScale.ScaleX = 1.0;
        LogoTileScale.ScaleY = 1.0;
    }

    // ---- Hold "Hold to Protect" pill button to turn ON ----
    private void HoldPill_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_config.IsProtectionLocked) return;
        _isHolding = true;
        _holdProgress = 0;
        HoldPillFill.Width = 0;
        _holdTimer.Start();
    }

    private void HoldPill_MouseUp(object sender, MouseButtonEventArgs e) => CancelHold();
    private void HoldPill_MouseLeave(object sender, MouseEventArgs e) => CancelHold();

    private void CancelHold()
    {
        if (!_isHolding) return;
        _isHolding = false;
        _holdTimer.Stop();
        _holdProgress = 0;
        HoldPillFill.Width = 0;
        HoldPillText.Foreground = (Brush)FindResource("GoldLightBrush");
    }

    private async void HoldTimer_Tick(object? sender, EventArgs e)
    {
        if (!_isHolding) return;
        _holdProgress += 0.016 / HoldDurationSeconds;
        double maxW = HoldPillButton.ActualWidth > 0 ? HoldPillButton.ActualWidth : 310;

        if (_holdProgress >= 1.0)
        {
            _isHolding = false;
            _holdTimer.Stop();
            HoldPillFill.Width = maxW;
            await LockProtectionAsync();
            HoldPillFill.Width = 0;
            HoldPillText.Foreground = (Brush)FindResource("GoldLightBrush");
        }
        else
        {
            HoldPillFill.Width = maxW * _holdProgress;
            HoldPillText.Foreground = _holdProgress > 0.55
                ? new SolidColorBrush(Color.FromRgb(10, 10, 10))
                : (Brush)FindResource("GoldLightBrush");
        }
    }

    private async Task LockProtectionAsync()
    {
        if (_serviceRunning)
        {
            var resp = await PipeClient.SendAsync(new PipeRequest { Action = "lock" });
            if (resp is not { Success: true })
            {
                MessageBox.Show(resp?.Message ?? "Failed to lock.", "ProtectMe");
                return;
            }
        }
        else
        {
            _config.IsProtectionLocked = true;
            ConfigStore.Save(_config);
        }
        await RefreshStateAsync();
    }

    private async Task UnlockProtectionAsync()
    {
        string? pw = null;
        bool hasPw = _config.HasActivePasswordMethod;
        bool hasScan = _config.HasActiveScanMethod;

        if (hasPw && hasScan)
        {
            var chooser = new ChooseUnlockKeyDialog { Owner = this };
            if (chooser.ShowDialog() != true) return;
            pw = chooser.SelectedMethod == "scan"
                ? PromptWebcamScan("Unlock Protection", "Hold your saved QR code or barcode up to the webcam.")
                : PromptPassword("Unlock Protection", "Enter your Master Password or PIN to turn off ProtectMe.");
            if (pw == null) return;
        }
        else if (hasScan)
        {
            pw = PromptWebcamScan("Unlock Protection", "Hold your saved QR code or barcode up to the webcam.");
            if (pw == null) return;
        }
        else if (hasPw)
        {
            pw = PromptPassword("Unlock Protection", "Enter your Master Password or PIN to turn off ProtectMe.");
            if (pw == null) return;
        }

        if (_serviceRunning)
        {
            var resp = await PipeClient.SendAsync(new PipeRequest { Action = "unlock", Password = pw ?? string.Empty });
            if (resp is not { Success: true })
            {
                MessageBox.Show(resp?.Message ?? "Unlock failed.", "ProtectMe", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }
        else
        {
            if (_config.HasPassword && !SecurityHelper.VerifyPassword(pw ?? string.Empty, _config.PasswordHash, _config.PasswordSalt))
            {
                MessageBox.Show("Incorrect master password.", "ProtectMe", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _config.IsProtectionLocked = false;
            _config.LockedUntilUtc = null;
            ConfigStore.Save(_config);
        }
        await RefreshStateAsync();
    }

    private string? PromptPassword(string title, string prompt)
    {
        var dlg = new PasswordDialog(title, prompt) { Owner = this };
        return dlg.ShowDialog() == true ? dlg.EnteredPassword : null;
    }

    private string? PromptUnlockKey(string title, string prompt)
    {
        bool hasPw = _config.HasActivePasswordMethod;
        bool hasScan = _config.HasActiveScanMethod;
        if (!hasPw && !hasScan) return string.Empty;

        if (hasPw && hasScan)
        {
            var chooser = new ChooseUnlockKeyDialog { Owner = this };
            if (chooser.ShowDialog() != true) return null;
            return chooser.SelectedMethod == "scan"
                ? PromptWebcamScan(title, "Hold your saved QR code or barcode up to the webcam.")
                : PromptPassword(title, prompt);
        }
        return hasScan
            ? PromptWebcamScan(title, "Hold your saved QR code or barcode up to the webcam.")
            : PromptPassword(title, prompt);
    }

    private async Task<bool> PushConfigAsync(string? password = null)
    {
        if (_serviceRunning)
        {
            var resp = await PipeClient.SendAsync(new PipeRequest
            {
                Action = "update_config",
                Password = password,
                Config = _config
            });

            if (resp is not { Success: true })
            {
                MessageBox.Show(resp?.Message ?? "Could not update service.", "ProtectMe", MessageBoxButton.OK, MessageBoxImage.Warning);
                await RefreshStateAsync();
                return false;
            }
            if (resp.Config != null) _config = resp.Config;
            BindUi();
            return true;
        }
        else
        {
            ConfigStore.Save(_config);
            BindUi();
            return true;
        }
    }

    private void BindTboneWebsiteCards()
    {
        bool sbOn = _config.SafeBrowsingEnabled;
        SafeBrowsingIcon.Source = sbOn ? _safeBrowsingGold : _safeBrowsingGray;
        SafeBrowsingCard.BorderBrush = (Brush)FindResource(sbOn ? "GoldBrush" : "CardBorderBrush");
        SafeBrowsingCard.Background = new SolidColorBrush(sbOn ? Color.FromRgb(31, 26, 15) : Color.FromRgb(18, 18, 18));
        SafeBrowsingPill.Background = sbOn ? (Brush)FindResource("GoldGradientBrush") : new SolidColorBrush(Color.FromRgb(34, 32, 28));
        SafeBrowsingPillText.Text = sbOn ? "On" : "Off";
        SafeBrowsingPillText.Foreground = sbOn ? new SolidColorBrush(Color.FromRgb(10, 10, 10)) : (Brush)FindResource("MutedBrush");

        bool pornOn = _config.BlockPornEnabled;
        BlockPornCard.BorderBrush = (Brush)FindResource(pornOn ? "GoldBrush" : "CardBorderBrush");
        BlockPornCard.Background = new SolidColorBrush(pornOn ? Color.FromRgb(31, 26, 15) : Color.FromRgb(18, 18, 18));
        BlockPornIconRing.BorderBrush = (Brush)FindResource(pornOn ? "GoldBrush" : "CardBorderBrush");
        BlockPornInnerCircle.Stroke = (Brush)FindResource(pornOn ? "GoldBrush" : "MutedBrush");
        BlockPornIconText.Foreground = (Brush)FindResource(pornOn ? "GoldLightBrush" : "MutedBrush");
        BlockPornSlash.Stroke = (Brush)FindResource(pornOn ? "GoldBrush" : "MutedBrush");
        BlockPornPill.Background = pornOn ? (Brush)FindResource("GoldGradientBrush") : new SolidColorBrush(Color.FromRgb(34, 32, 28));
        BlockPornPillText.Text = pornOn ? "On" : "Off";
        BlockPornPillText.Foreground = pornOn ? new SolidColorBrush(Color.FromRgb(10, 10, 10)) : (Brush)FindResource("MutedBrush");

        bool imgOn = _config.BlockImageVideoSearch;
        BlockImagesIcon.Source = imgOn ? _blockImagesGold : _blockImagesGray;
        BlockImagesCard.BorderBrush = (Brush)FindResource(imgOn ? "GoldBrush" : "CardBorderBrush");
        BlockImagesCard.Background = new SolidColorBrush(imgOn ? Color.FromRgb(31, 26, 15) : Color.FromRgb(18, 18, 18));
        BlockImagesPill.Background = imgOn ? (Brush)FindResource("GoldGradientBrush") : new SolidColorBrush(Color.FromRgb(34, 32, 28));
        BlockImagesPillText.Text = imgOn ? "On" : "Off";
        BlockImagesPillText.Foreground = imgOn ? new SolidColorBrush(Color.FromRgb(10, 10, 10)) : (Brush)FindResource("MutedBrush");
    }

    private bool IsRuleLockActive() => _config.IsProtectionLocked || _config.HasPassword;
    private string RuleUntilText() => _config.IsProtectionLocked ? "Protection is turned off" : "your Password or PIN is removed";

    private async void SafeBrowsingCard_Click(object sender, MouseButtonEventArgs e)
    {
        // Matches Tbone Browser Android (SettingsPage.java):
        // Safe Browsing loosens Whitelist Only -> while Protection/Password is active:
        // - OFF = LOCKED OFF (cannot turn ON)
        // - ON = can turn OFF with an Agree warning popup (once off, stays locked off)
        if (IsRuleLockActive())
        {
            if (!_config.SafeBrowsingEnabled)
            {
                new ToggleToastDialog("Safe Browsing: Locked off", $"Cannot be turned on until {RuleUntilText()}.") { Owner = this }.Show();
                return;
            }
            var agree = new GoldAgreeDialog(
                "Turn Off Safe Browsing?",
                $"Once turned off, you won't be able to turn it back on until {RuleUntilText()}.",
                "Turn Off") { Owner = this };
            if (agree.ShowDialog() != true) return;

            _config.SafeBrowsingEnabled = false;
            await PushConfigAsync();
            new ToggleToastDialog("Safe Browsing: Locked off", $"Locked off until {RuleUntilText()}.") { Owner = this }.Show();
            return;
        }

        _config.SafeBrowsingEnabled = !_config.SafeBrowsingEnabled;
        await PushConfigAsync();

        string title = _config.SafeBrowsingEnabled ? "Safe Browsing: On" : "Safe Browsing: Off";
        string body = _config.SafeBrowsingEnabled
            ? "• Browse the web freely\n• Images & thumbnails: black screen\n• Downloads blocked\n• Whitelist websites not limited"
            : "Images and downloads work as normal.";
        new ToggleToastDialog(title, body) { Owner = this }.Show();
    }

    private async void BlockPornCard_Click(object sender, MouseButtonEventArgs e)
    {
        // Tightens protection -> while Protection/Password is active:
        // - ON = LOCKED ON (cannot turn OFF)
        // - OFF = can turn ON with an Agree warning popup (once on, stays locked on)
        if (IsRuleLockActive())
        {
            if (_config.BlockPornEnabled)
            {
                new ToggleToastDialog("Pornography Blocker: Locked on", $"Cannot be turned off until {RuleUntilText()}.") { Owner = this }.Show();
                return;
            }
            var agree = new GoldAgreeDialog(
                "Turn On Pornography Blocker?",
                $"Once turned on, you won't be able to turn it off until {RuleUntilText()}.",
                "Turn On") { Owner = this };
            if (agree.ShowDialog() != true) return;

            _config.BlockPornEnabled = true;
            await PushConfigAsync();
            new ToggleToastDialog("Pornography Blocker: Locked on", $"Locked on until {RuleUntilText()}.") { Owner = this }.Show();
            return;
        }

        _config.BlockPornEnabled = !_config.BlockPornEnabled;
        await PushConfigAsync();

        string title = _config.BlockPornEnabled ? "Pornography Blocker: On" : "Pornography Blocker: Off";
        string body = _config.BlockPornEnabled
            ? "Pornography Websites Blocked"
            : "Pornography Blocker is off.";
        new ToggleToastDialog(title, body) { Owner = this }.Show();
    }

    private async void BlockImagesCard_Click(object sender, MouseButtonEventArgs e)
    {
        // Matches Tbone Browser Android (SettingsPage.java):
        // Tightens protection -> while Protection/Password is active:
        // - ON = LOCKED ON (cannot turn OFF)
        // - OFF = can turn ON with an Agree warning popup (once on, stays locked on)
        if (IsRuleLockActive())
        {
            if (_config.BlockImageVideoSearch)
            {
                new ToggleToastDialog("Block Image & Video Search: Locked on", $"Cannot be turned off until {RuleUntilText()}.") { Owner = this }.Show();
                return;
            }
            var agree = new GoldAgreeDialog(
                "Turn On Block Image & Video?",
                $"Once turned on, you won't be able to turn it off until {RuleUntilText()}.",
                "Turn On") { Owner = this };
            if (agree.ShowDialog() != true) return;

            _config.BlockImageVideoSearch = true;
            await PushConfigAsync();
            new ToggleToastDialog("Block Image & Video Search: Locked on", $"Locked on until {RuleUntilText()}.") { Owner = this }.Show();
            return;
        }

        _config.BlockImageVideoSearch = !_config.BlockImageVideoSearch;
        await PushConfigAsync();

        string title = _config.BlockImageVideoSearch ? "Block Image & Video Search: On" : "Block Image & Video Search: Off";
        string body = _config.BlockImageVideoSearch
            ? "Blocked across all major search engines."
            : "Image and video search works as normal.";
        new ToggleToastDialog(title, body) { Owner = this }.Show();
    }

    private async void HomeWebsiteProtectionCheck_Click(object sender, RoutedEventArgs e)
    {
        bool turningOn = HomeWebsiteProtectionCheck.IsChecked == true;
        await ToggleWebsiteProtectionAsync(turningOn);
    }

    private async Task ToggleWebsiteProtectionAsync(bool turningOn)
    {
        // Can switch ON while protection is ON, but CANNOT switch OFF until Protection is OFF!
        if (!turningOn && _config.IsProtectionLocked)
        {
            HomeWebsiteProtectionCheck.IsChecked = true;
            new ToggleToastDialog("Website Protection: Locked on", "Cannot be turned off while Protection is ON.") { Owner = this }.Show();
            return;
        }

        // If turning ON, check 7-day trial / Websites Pro license
        if (turningOn && !LicenseService.HasWebsitesAccess(_config))
        {
            HomeWebsiteProtectionCheck.IsChecked = false;

            if (!_config.TrialStartedUtc.HasValue && !_config.IsPremiumActive)
            {
                // First time: show radiant 24K Gold 7-day free trial intro popup
                var intro = new WebsitesIntroDialog { Owner = this };
                if (intro.ShowDialog() == true)
                {
                    _config.TrialStartedUtc = DateTime.UtcNow;
                    _config.WebsitesIntroShown = true;
                    _config.WhitelistOnlyWebsites = true;
                    await PushConfigAsync();
                    new ToggleToastDialog("Website Protection: On", "7-day free trial started! Only whitelisted websites are allowed.") { Owner = this }.Show();
                }
                return;
            }

            // 7-day trial expired: show beautiful 24K Gold upgrade / license key popup
            var dlg = new PremiumDialog(0) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                if (dlg.LicenseActivated)
                {
                    _config.IsPremiumActive = true;
                    _config.LicenseKey = dlg.ActivatedKey;
                    _config.LicenseInstanceId = dlg.ActivatedInstanceId;
                    _config.WhitelistOnlyWebsites = true;
                    await PushConfigAsync();
                    new ToggleToastDialog("Website Protection: On", "Websites Pro activated! Only whitelisted websites are allowed.") { Owner = this }.Show();
                }
                else if (dlg.PromoWeekGranted)
                {
                    _config.TrialStartedUtc = DateTime.UtcNow;
                    _config.WhitelistOnlyWebsites = true;
                    await PushConfigAsync();
                    new ToggleToastDialog("Website Protection: On", "Promo week activated! Only whitelisted websites are allowed.") { Owner = this }.Show();
                }
            }
            return;
        }

        _config.WhitelistOnlyWebsites = turningOn;
        await PushConfigAsync();
    }

    private void OpenWhitelistWebsites_Click(object sender, RoutedEventArgs e)
    {
        PageHeaderTitle.Text = "W E B S I T E S";
        WebsitesHubView.Visibility = Visibility.Collapsed;
        WhitelistWebsitesSubView.Visibility = Visibility.Visible;
        WhitelistPagesSubView.Visibility = Visibility.Collapsed;
    }

    private void OpenWhitelistPages_Click(object sender, RoutedEventArgs e)
    {
        PageHeaderTitle.Text = "W E B P A G E S";
        WebsitesHubView.Visibility = Visibility.Collapsed;
        WhitelistWebsitesSubView.Visibility = Visibility.Collapsed;
        WhitelistPagesSubView.Visibility = Visibility.Visible;
    }

    private void BackToWebsites_Click(object sender, RoutedEventArgs e)
    {
        PageHeaderTitle.Text = "W E B S I T E S";
        WebsitesHubView.Visibility = Visibility.Visible;
        WhitelistWebsitesSubView.Visibility = Visibility.Collapsed;
        WhitelistPagesSubView.Visibility = Visibility.Collapsed;
    }

    private void OpenWhitelistLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string raw || string.IsNullOrWhiteSpace(raw)) return;
        string url = raw.Contains("://", StringComparison.Ordinal) ? raw : "https://" + raw;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch { }
    }

    private string _detectedOfficialSite = string.Empty;

    private static string ExtractRootDomain(string raw)
    {
        string dom = SecurityHelper.NormalizeDomain(raw);
        if (string.IsNullOrWhiteSpace(dom) || !dom.Contains('.')) return string.Empty;
        string[] parts = dom.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length <= 2) return dom;
        string lastTwo = $"{parts[^2]}.{parts[^1]}";
        string[] twoPartTlds = { "co.uk", "org.uk", "ac.uk", "gov.uk", "com.au", "co.nz", "co.jp", "com.br", "co.za" };
        if (twoPartTlds.Contains(lastTwo, StringComparer.OrdinalIgnoreCase) && parts.Length >= 3)
            return $"{parts[^3]}.{lastTwo}";
        return lastTwo;
    }

    private void NewSiteInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        string raw = NewSiteInput.Text.Trim();
        string root = ExtractRootDomain(raw);
        if (!string.IsNullOrWhiteSpace(root) && !root.Equals(raw, StringComparison.OrdinalIgnoreCase))
        {
            _detectedOfficialSite = root;
            DetectedWebsitePill.Content = $"✓  Official website: {root}  —  Click to Allow";
            DetectedWebsitePill.Visibility = Visibility.Visible;
        }
        else
        {
            _detectedOfficialSite = string.Empty;
            DetectedWebsitePill.Visibility = Visibility.Collapsed;
        }
    }

    private async void DetectedWebsitePill_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_detectedOfficialSite)) return;
        string site = _detectedOfficialSite;
        NewSiteInput.Text = string.Empty;
        DetectedWebsitePill.Visibility = Visibility.Collapsed;
        await AddWhitelistItemAsync(site, WhitelistScope.WholeWebsite);
    }

    private async void AddWholeWebsite_Click(object sender, RoutedEventArgs e)
    {
        await AddWhitelistItemAsync(NewSiteInput.Text, WhitelistScope.WholeWebsite);
        NewSiteInput.Text = string.Empty;
    }

    private async void AddSpecificWebpage_Click(object sender, RoutedEventArgs e)
    {
        await AddWhitelistItemAsync(NewPageInput.Text, WhitelistScope.SpecificWebpage);
        NewPageInput.Text = string.Empty;
    }

    private async void AllowRecentSite_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is BlockedEvent ev)
            await AddWhitelistItemAsync(ev.Domain, WhitelistScope.WholeWebsite);
    }

    private async void AllowRecentPage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is BlockedEvent ev)
            await AddWhitelistItemAsync(ev.Target, WhitelistScope.SpecificWebpage);
    }

    private async Task AddWhitelistItemAsync(string rawValue, WhitelistScope scope)
    {
        if (string.IsNullOrWhiteSpace(rawValue)) return;
        bool needKey = _config.IsProtectionLocked && _config.HasAnyActiveKey;
        string? pw = needKey ? PromptUnlockKey("Whitelist Site", "Enter your Master Password or PIN to add to whitelist.") : null;
        if (needKey && pw == null) return;

        var entry = new WhitelistEntry { Value = rawValue.Trim(), Scope = scope };

        if (_serviceRunning)
        {
            var resp = await PipeClient.SendAsync(new PipeRequest
            {
                Action = "add_whitelist",
                Password = pw,
                WhitelistEntry = entry
            });
            if (resp is not { Success: true })
            {
                MessageBox.Show(resp?.Message ?? "Failed to add.", "ProtectMe", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }
        else
        {
            entry.Value = scope == WhitelistScope.WholeWebsite
                ? SecurityHelper.NormalizeDomain(entry.Value)
                : SecurityHelper.NormalizeWebpageUrl(entry.Value);
            _config.WebsiteWhitelist.Insert(0, entry);
            ConfigStore.Save(_config);
        }

        await RefreshStateAsync();
    }

    private async void RemoveWhitelist_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string id) return;
        bool needPw = _config.IsProtectionLocked && _config.HasPassword;
        string? pw = needPw ? PromptPassword("Remove Whitelist", "Enter Master Password to remove this site.") : null;
        if (needPw && pw == null) return;

        if (_serviceRunning)
        {
            var resp = await PipeClient.SendAsync(new PipeRequest { Action = "remove_whitelist", Password = pw, EntryId = id });
            if (resp is not { Success: true })
            {
                MessageBox.Show(resp?.Message ?? "Failed to remove.", "ProtectMe", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }
        else
        {
            _config.WebsiteWhitelist.RemoveAll(x => x.Id == id);
            ConfigStore.Save(_config);
        }
        await RefreshStateAsync();
    }

    private string? _activeKeyListType; // "Password" | "QR" | "Barcode"
    private bool _editingPassword;

    private string? PromptWebcamScan(string title, string hint, string? filterType = null, bool confirmTwice = false)
    {
        var dlg = new WebcamScannerDialog(title, hint, filterType, confirmTwice) { Owner = this };
        return dlg.ShowDialog() == true ? dlg.ScannedValue : null;
    }

    private async void KeysVaultUnlock_Click(object sender, RoutedEventArgs e)
    {
        await UnlockProtectionAsync();
    }

    private void KeysLockedToast() =>
        new ToggleToastDialog("Keys Locked", "Keys are locked while protection is on. Turn protection off to change them.") { Owner = this }.Show();

    private void BindKeyListSubView()
    {
        if (_activeKeyListType == null) return;
        var list = _config.UnlockKeys.Where(k => k.Type == _activeKeyListType).ToList();
        KeyListTitle.Text = _activeKeyListType switch
        {
            "Password" => "Passwords & PINs",
            "QR" => "QR Codes",
            _ => "Barcodes"
        };
        KeyListSubtitle.Text = $"{list.Count} saved";
        KeyListEmptyText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        KeyListControl.ItemsSource = null;
        KeyListControl.ItemsSource = list;
        NewKeyLabelBox.Visibility = _activeKeyListType == "Password" ? Visibility.Collapsed : Visibility.Visible;
        AddKeyPrimaryBtn.Content = _activeKeyListType switch
        {
            "Password" => "+  Add Password or PIN",
            "QR" => "+  Scan QR Code with Webcam",
            _ => "+  Scan Barcode with Webcam"
        };
    }

    private void OpenPasswordsKeyList_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement fe && fe.TemplatedParent is CheckBox) return;
        _activeKeyListType = "Password";
        BindUi();
    }

    private void OpenQrKeyList_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement fe && fe.TemplatedParent is CheckBox) return;
        _activeKeyListType = "QR";
        BindUi();
    }

    private void OpenBarcodeKeyList_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement fe && fe.TemplatedParent is CheckBox) return;
        _activeKeyListType = "Barcode";
        BindUi();
    }

    private void BackToKeysHub_Click(object sender, RoutedEventArgs e)
    {
        _activeKeyListType = null;
        _editingPassword = false;
        BindUi();
    }

    private async void MethodPasswordToggle_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_config.IsProtectionLocked) { KeysLockedToast(); BindUi(); return; }
        bool on = MethodPasswordToggle.IsChecked == true;
        if (on && !_config.HasPassword)
        {
            MethodPasswordToggle.IsChecked = false;
            new ToggleToastDialog("No Password Set", "Add a Password or PIN first.") { Owner = this }.Show();
            return;
        }
        _config.PasswordUnlockEnabled = on;
        await PushConfigAsync();
    }

    private async void MethodQrToggle_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_config.IsProtectionLocked) { KeysLockedToast(); BindUi(); return; }
        bool on = MethodQrToggle.IsChecked == true;
        if (on && !_config.UnlockKeys.Any(k => k.Type == "QR"))
        {
            MethodQrToggle.IsChecked = false;
            new ToggleToastDialog("No QR Code Saved", "Add a QR Code key first.") { Owner = this }.Show();
            return;
        }
        _config.QrUnlockEnabled = on;
        await PushConfigAsync();
    }

    private async void MethodBarcodeToggle_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_config.IsProtectionLocked) { KeysLockedToast(); BindUi(); return; }
        bool on = MethodBarcodeToggle.IsChecked == true;
        if (on && !_config.UnlockKeys.Any(k => k.Type == "Barcode"))
        {
            MethodBarcodeToggle.IsChecked = false;
            new ToggleToastDialog("No Barcode Saved", "Add a Barcode key first.") { Owner = this }.Show();
            return;
        }
        _config.BarcodeUnlockEnabled = on;
        await PushConfigAsync();
    }

    private async void AddKeyPrimary_Click(object sender, RoutedEventArgs e)
    {
        if (_config.IsProtectionLocked) { KeysLockedToast(); return; }
        if (_activeKeyListType == "Password")
        {
            _editingPassword = true;
            BindUi();
            return;
        }

        string kind = _activeKeyListType ?? "QR";
        string label = NewKeyLabelBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(label))
            label = $"{kind} Key #{_config.UnlockKeys.Count(k => k.Type == kind) + 1}";

        string? scanned = PromptWebcamScan(
            $"Add {kind} Key",
            $"Hold your {kind} up to the webcam twice to confirm.",
            kind,
            confirmTwice: true);
        if (string.IsNullOrWhiteSpace(scanned)) return;

        var (hash, salt) = SecurityHelper.HashPassword(scanned);
        _config.UnlockKeys.Add(new UnlockKeyEntry
        {
            Type = kind,
            Label = label,
            Hash = hash,
            Salt = salt
        });
        if (kind == "QR") _config.QrUnlockEnabled = true;
        if (kind == "Barcode") _config.BarcodeUnlockEnabled = true;
        NewKeyLabelBox.Text = string.Empty;
        await PushConfigAsync();
        new ToggleToastDialog($"{kind} Key Saved", $"'{label}' added and enabled for webcam unlock.") { Owner = this }.Show();
    }

    private async void GenerateQrKey_Click(object sender, RoutedEventArgs e)
    {
        if (_config.IsProtectionLocked) { KeysLockedToast(); return; }
        string label = NewKeyLabelBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(label))
            label = $"ProtectMe QR #{_config.UnlockKeys.Count(k => k.Type == "QR") + 1}";

        var sfd = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save ProtectMe QR Key PNG",
            Filter = "PNG Image (*.png)|*.png",
            FileName = $"ProtectMe-QR-Key-{DateTime.Now:yyyyMMdd-HHmm}.png"
        };
        if (sfd.ShowDialog() != true) return;

        string secret = "PROTECTME-KEY-" + Guid.NewGuid().ToString("N").ToUpperInvariant();
        WebcamScannerDialog.SaveQrCodePng(secret, sfd.FileName);

        var (hash, salt) = SecurityHelper.HashPassword(secret);
        _config.UnlockKeys.Add(new UnlockKeyEntry
        {
            Type = "QR",
            Label = label,
            Hash = hash,
            Salt = salt
        });
        _config.QrUnlockEnabled = true;
        NewKeyLabelBox.Text = string.Empty;
        await PushConfigAsync();
        new ToggleToastDialog("QR Key Generated & Saved", $"Print or save '{System.IO.Path.GetFileName(sfd.FileName)}' somewhere hard to reach!") { Owner = this }.Show();
    }

    private async void DeleteUnlockKey_Click(object sender, RoutedEventArgs e)
    {
        if (_config.IsProtectionLocked) { KeysLockedToast(); return; }
        if (sender is not Button btn || btn.Tag is not string id) return;
        _config.UnlockKeys.RemoveAll(k => k.Id == id);
        if (!_config.UnlockKeys.Any(k => k.Type == "QR")) _config.QrUnlockEnabled = false;
        if (!_config.UnlockKeys.Any(k => k.Type == "Barcode")) _config.BarcodeUnlockEnabled = false;
        await PushConfigAsync();
    }

    private void ChangePasswordBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_config.IsProtectionLocked) return;
        _editingPassword = true;
        BindUi();
    }

    private void CancelChangePassword_Click(object sender, RoutedEventArgs e)
    {
        _editingPassword = false;
        BindUi();
    }

    private void ModePassword_Click(object sender, RoutedEventArgs e)
    {
        _isPinMode = false;
        ModePasswordBtn.ClearValue(BackgroundProperty);
        ModePasswordBtn.ClearValue(ForegroundProperty);
        ModePasswordBtn.ClearValue(BorderThicknessProperty);
        ModePasswordBtn.Style = (Style)FindResource("GoldButton");

        ModePinBtn.Style = null;
        ModePinBtn.Background = Brushes.Transparent;
        ModePinBtn.BorderThickness = new Thickness(0);
        ModePinBtn.Foreground = (Brush)FindResource("MutedBrush");

        PasswordFormPanel.Visibility = Visibility.Visible;
        PinPadPanel.Visibility = Visibility.Collapsed;
        SavePasswordBtn.Content = _config.HasPassword ? "Update Password" : "Save Password";
        ValidatePasswordFields();
    }

    private void ModePin_Click(object sender, RoutedEventArgs e)
    {
        _isPinMode = true;
        ModePinBtn.ClearValue(BackgroundProperty);
        ModePinBtn.ClearValue(ForegroundProperty);
        ModePinBtn.ClearValue(BorderThicknessProperty);
        ModePinBtn.Style = (Style)FindResource("GoldButton");

        ModePasswordBtn.Style = null;
        ModePasswordBtn.Background = Brushes.Transparent;
        ModePasswordBtn.BorderThickness = new Thickness(0);
        ModePasswordBtn.Foreground = (Brush)FindResource("MutedBrush");

        PasswordFormPanel.Visibility = Visibility.Collapsed;
        PinPadPanel.Visibility = Visibility.Visible;
        ResetPinPad();
    }

    private void ResetPinPad()
    {
        _pinBuffer = string.Empty;
        _pinFirstEntry = string.Empty;
        PinPadStepLabel.Text = "ENTER 4-DIGIT PIN";
        PinPadStatusText.Text = string.Empty;
        UpdatePinDots();
    }

    private void UpdatePinDots()
    {
        var gold = (Brush)FindResource("GoldGradientBrush");
        System.Windows.Shapes.Ellipse[] dots = { PinDot0, PinDot1, PinDot2, PinDot3 };
        for (int i = 0; i < 4; i++)
            dots[i].Fill = i < _pinBuffer.Length ? gold : Brushes.Transparent;
    }

    private async void PinDigit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string d || _pinBuffer.Length >= 4) return;
        _pinBuffer += d;
        UpdatePinDots();

        if (_pinBuffer.Length < 4) return;

        if (string.IsNullOrEmpty(_pinFirstEntry))
        {
            _pinFirstEntry = _pinBuffer;
            _pinBuffer = string.Empty;
            PinPadStepLabel.Text = "CONFIRM 4-DIGIT PIN";
            PinPadStatusText.Foreground = (Brush)FindResource("MutedBrush");
            PinPadStatusText.Text = "Enter the same 4 digits again";
            UpdatePinDots();
        }
        else if (_pinBuffer != _pinFirstEntry)
        {
            PinPadStatusText.Foreground = (Brush)FindResource("DangerBrush");
            PinPadStatusText.Text = "PINs did not match — try again";
            _pinFirstEntry = string.Empty;
            _pinBuffer = string.Empty;
            PinPadStepLabel.Text = "ENTER 4-DIGIT PIN";
            UpdatePinDots();
        }
        else
        {
            string? currentPw = null;
            if (_config.HasPassword)
            {
                currentPw = PromptPassword("Verify Current Key", "Enter your current password or PIN to save the new 4-digit PIN.");
                if (currentPw == null) { ResetPinPad(); return; }
            }

            string newPin = _pinBuffer;
            if (_serviceRunning)
            {
                var resp = await PipeClient.SendAsync(new PipeRequest { Action = "set_password", Password = currentPw, NewPassword = newPin });
                if (resp is not { Success: true })
                {
                    PinPadStatusText.Foreground = (Brush)FindResource("DangerBrush");
                    PinPadStatusText.Text = resp?.Message ?? "Could not save PIN.";
                    _pinFirstEntry = string.Empty;
                    _pinBuffer = string.Empty;
                    PinPadStepLabel.Text = "ENTER 4-DIGIT PIN";
                    UpdatePinDots();
                    return;
                }
            }
            else
            {
                var (hash, salt) = SecurityHelper.HashPassword(newPin);
                _config.PasswordHash = hash;
                _config.PasswordSalt = salt;
                ConfigStore.Save(_config);
            }

            _pinFirstEntry = string.Empty;
            _pinBuffer = string.Empty;
            PinPadStepLabel.Text = "ENTER 4-DIGIT PIN";
            PinPadStatusText.Foreground = (Brush)FindResource("GoldLightBrush");
            PinPadStatusText.Text = "4-Digit PIN saved ✓";
            UpdatePinDots();
            await RefreshStateAsync();
        }
    }

    private void PinClear_Click(object sender, RoutedEventArgs e) => ResetPinPad();

    private void PinBackspace_Click(object sender, RoutedEventArgs e)
    {
        if (_pinBuffer.Length > 0)
        {
            _pinBuffer = _pinBuffer[..^1];
            UpdatePinDots();
        }
    }

    private void ToggleShowPw_Click(object sender, RoutedEventArgs e)
    {
        _showPasswords = !_showPasswords;
        _syncingPw = true;
        try
        {
            if (_showPasswords)
            {
                CurrentPwPlain.Text = CurrentPwBox.Password;
                NewPwPlain.Text = NewPwBox.Password;
                ConfirmPwPlain.Text = ConfirmPwBox.Password;
            }
            else
            {
                CurrentPwBox.Password = CurrentPwPlain.Text;
                NewPwBox.Password = NewPwPlain.Text;
                ConfirmPwBox.Password = ConfirmPwPlain.Text;
            }
            CurrentPwBox.Visibility = _showPasswords ? Visibility.Collapsed : Visibility.Visible;
            CurrentPwPlain.Visibility = _showPasswords ? Visibility.Visible : Visibility.Collapsed;
            NewPwBox.Visibility = _showPasswords ? Visibility.Collapsed : Visibility.Visible;
            NewPwPlain.Visibility = _showPasswords ? Visibility.Visible : Visibility.Collapsed;
            ConfirmPwBox.Visibility = _showPasswords ? Visibility.Collapsed : Visibility.Visible;
            ConfirmPwPlain.Visibility = _showPasswords ? Visibility.Visible : Visibility.Collapsed;
        }
        finally { _syncingPw = false; }
    }

    private void PwField_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncingPw) return;
        ValidatePasswordFields();
    }

    private void PwPlain_Changed(object sender, TextChangedEventArgs e)
    {
        if (_syncingPw) return;
        ValidatePasswordFields();
    }

    private (string Current, string NewVal, string Confirm) GetPwInputs()
    {
        return _showPasswords
            ? (CurrentPwPlain.Text, NewPwPlain.Text, ConfirmPwPlain.Text)
            : (CurrentPwBox.Password, NewPwBox.Password, ConfirmPwBox.Password);
    }

    private bool ValidatePasswordFields()
    {
        var (_, newVal, confirm) = GetPwInputs();
        if (string.IsNullOrEmpty(newVal) && string.IsNullOrEmpty(confirm))
        {
            PwValidationText.Text = string.Empty;
            return false;
        }
        if (_isPinMode)
        {
            if (!newVal.All(char.IsDigit) || newVal.Length < 4 || newVal.Length > 8)
            {
                PwValidationText.Foreground = (Brush)FindResource("DangerBrush");
                PwValidationText.Text = "PIN must be 4 to 8 numbers only.";
                return false;
            }
        }
        else if (newVal.Length < 4)
        {
            PwValidationText.Foreground = (Brush)FindResource("DangerBrush");
            PwValidationText.Text = "Password must be at least 4 characters.";
            return false;
        }

        if (!string.IsNullOrEmpty(confirm) && newVal != confirm)
        {
            PwValidationText.Foreground = (Brush)FindResource("DangerBrush");
            PwValidationText.Text = _isPinMode ? "PINs do not match." : "Passwords do not match.";
            return false;
        }

        if (newVal == confirm)
        {
            PwValidationText.Foreground = (Brush)FindResource("GoldLightBrush");
            PwValidationText.Text = _isPinMode ? "PINs match ✓" : "Passwords match ✓";
            return true;
        }

        PwValidationText.Text = string.Empty;
        return false;
    }

    private async void SavePasswordForm_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidatePasswordFields())
        {
            var (_, nv, cf) = GetPwInputs();
            if (nv != cf)
            {
                PwValidationText.Foreground = (Brush)FindResource("DangerBrush");
                PwValidationText.Text = _isPinMode ? "Please confirm your PIN twice." : "Please confirm your password twice.";
            }
            return;
        }

        var (_, newPw, _) = GetPwInputs();

        var (hash, salt) = SecurityHelper.HashPassword(newPw);
        int nextNum = _config.UnlockKeys.Count(k => k.Type == "Password") + 1;
        _config.UnlockKeys.Add(new UnlockKeyEntry
        {
            Type = "Password",
            Label = _isPinMode ? $"PIN #{nextNum}" : $"Password #{nextNum}",
            Hash = hash,
            Salt = salt
        });
        _config.PasswordHash = string.Empty;
        _config.PasswordSalt = string.Empty;
        _config.PasswordUnlockEnabled = true;
        await PushConfigAsync();

        CurrentPwBox.Password = CurrentPwPlain.Text = string.Empty;
        NewPwBox.Password = NewPwPlain.Text = string.Empty;
        ConfirmPwBox.Password = ConfirmPwPlain.Text = string.Empty;
        PwValidationText.Text = string.Empty;
        _editingPassword = false;
        BindUi();
        new ToggleToastDialog(_isPinMode ? "PIN Saved" : "Password Saved", "Added to your Keys Vault.") { Owner = this }.Show();
    }

    private async void AddCustomApp_Click(object sender, RoutedEventArgs e)
    {
        string raw = CustomAppInput.Text.Trim().ToLowerInvariant();
        if (raw.EndsWith(".exe")) raw = raw[..^4];
        if (string.IsNullOrWhiteSpace(raw)) return;

        string? pw = _config.IsProtectionLocked ? PromptPassword("Add Blocked App", "Enter Master Password to update blocked apps.") : null;
        if (_config.IsProtectionLocked && pw == null) return;

        var existing = _config.BlockedApps.FirstOrDefault(a => a.ProcessName.Equals(raw, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
            existing.IsEnabled = true;
        else
            _config.BlockedApps.Insert(0, new BlockedAppEntry { ProcessName = raw, DisplayName = raw, IsEnabled = true });

        CustomAppInput.Text = string.Empty;
        await PushConfigAsync(pw);
    }

    private async void AppToggle_Click(object sender, RoutedEventArgs e)
    {
        string? pw = _config.IsProtectionLocked ? PromptPassword("Update Blocked App", "Enter Master Password to change blocked apps.") : null;
        if (_config.IsProtectionLocked && pw == null) { await RefreshStateAsync(); return; }

        await PushConfigAsync(pw);
    }

    private void BindBlockedAppsGrid()
    {
        string q = AppSearchBox?.Text?.Trim() ?? string.Empty;
        var blocked = _config.BlockedApps.Where(a => a.IsEnabled).ToList();
        var unblocked = _config.BlockedApps
            .Where(a => !a.IsEnabled &&
                        (string.IsNullOrEmpty(q) ||
                         a.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                         a.ProcessName.Contains(q, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        BlockedTrayCountPill.Text = $"{blocked.Count} {(blocked.Count == 1 ? "app" : "apps")}";
        BlockedTrayItems.ItemsSource = null;
        BlockedTrayItems.ItemsSource = blocked;

        AddToBlockedHeader.Text = $"ADD TO BLOCKED · {unblocked.Count}";
        UnblockedGridItems.ItemsSource = null;
        UnblockedGridItems.ItemsSource = unblocked;
    }

    private void AppSearchBox_TextChanged(object sender, TextChangedEventArgs e) => BindBlockedAppsGrid();

    private async void BlockAppTile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not BlockedAppEntry app) return;
        // Same rule as ProtectMe Android: adding an app to Blocked is allowed with 1 tap!
        app.IsEnabled = true;
        await PushConfigAsync();
    }

    private async void UnblockAppTile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not BlockedAppEntry app) return;
        // Same rule as ProtectMe Android: unblocking while protected requires Master Password!
        string? pw = _config.IsProtectionLocked ? PromptPassword("Unblock App", $"Enter Master Password to unblock {app.DisplayName}.") : null;
        if (_config.IsProtectionLocked && pw == null) return;

        app.IsEnabled = false;
        await PushConfigAsync(pw);
    }

    private void OpenBlockedApps_Click(object sender, RoutedEventArgs e)
    {
        PageHeaderTitle.Text = "B L O C K E D   A P P S";
        RulesHubView.Visibility = Visibility.Collapsed;
        BlockedAppsSubView.Visibility = Visibility.Visible;
        OfflineAppsSubView.Visibility = Visibility.Collapsed;
        ScheduleSubView.Visibility = Visibility.Collapsed;
        BindBlockedAppsGrid();
    }

    private void BindOfflineAppsGrid()
    {
        string q = OfflineSearchBox?.Text?.Trim() ?? string.Empty;
        var offline = _config.OfflineApps.Where(a => a.IsEnabled).ToList();
        var available = _config.OfflineApps
            .Where(a => !a.IsEnabled &&
                        (string.IsNullOrEmpty(q) ||
                         a.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                         a.ProcessName.Contains(q, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        OfflineTrayCountPill.Text = $"{offline.Count} {(offline.Count == 1 ? "app" : "apps")}";
        OfflineTrayItems.ItemsSource = null;
        OfflineTrayItems.ItemsSource = offline;

        AddToOfflineHeader.Text = $"ADD TO OFFLINE · {available.Count}";
        OfflineGridItems.ItemsSource = null;
        OfflineGridItems.ItemsSource = available;
    }

    private void OfflineSearchBox_TextChanged(object sender, TextChangedEventArgs e) => BindOfflineAppsGrid();

    private async void AddOfflineTile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not BlockedAppEntry app) return;
        app.IsEnabled = true;

        var dlg = new GraceLoginDialog(app.DisplayName) { Owner = this };
        dlg.ShowDialog();
        app.GraceLogin10s = dlg.Add10Seconds;

        await PushConfigAsync();
    }

    private async void OfflineTrayTile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not BlockedAppEntry app) return;

        var res = MessageBox.Show(
            $"Remove {app.DisplayName} from Offline?\n\nYes = Remove from Offline\nNo = Toggle 10-second login window ({(app.GraceLogin10s ? "Currently ON" : "Currently OFF")})\nCancel = Keep as is",
            app.DisplayName,
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question);

        if (res == MessageBoxResult.Cancel) return;

        string? pw = _config.IsProtectionLocked ? PromptPassword("Offline App Options", $"Enter Master Password to update {app.DisplayName}.") : null;
        if (_config.IsProtectionLocked && pw == null) return;

        if (res == MessageBoxResult.Yes)
        {
            app.IsEnabled = false;
            app.GraceLogin10s = false;
        }
        else if (res == MessageBoxResult.No)
        {
            app.GraceLogin10s = !app.GraceLogin10s;
        }

        await PushConfigAsync(pw);
    }

    private void OpenOfflineApps_Click(object sender, RoutedEventArgs e)
    {
        PageHeaderTitle.Text = "A P P S   O F F L I N E";
        RulesHubView.Visibility = Visibility.Collapsed;
        BlockedAppsSubView.Visibility = Visibility.Collapsed;
        OfflineAppsSubView.Visibility = Visibility.Visible;
        ScheduleSubView.Visibility = Visibility.Collapsed;
        BindOfflineAppsGrid();
    }

    private void BindScheduleUi()
    {
        bool setOn = _config.SetTimeEnabled;
        bool weekOn = _config.ScheduleEnabled;

        SetTimeToggle.IsChecked = setOn;
        SetTimeStateLabel.Text = setOn ? "ON" : "OFF";
        SetTimeStateLabel.Foreground = (Brush)FindResource(setOn ? "GoldBrush" : "MutedBrush");
        SetTimeCard.BorderBrush = (Brush)FindResource(setOn ? "GoldBrush" : "CardBorderBrush");
        SetTimeSubText.Text = weekOn ? "Off while weekly is on" : "Protection switches on by itself";
        SetTimeAtBox.Text = _config.SetTimeAt;

        ScheduleEnabledToggle.IsChecked = weekOn;
        WeeklyStateLabel.Text = weekOn ? "ON" : "OFF";
        WeeklyStateLabel.Foreground = (Brush)FindResource(weekOn ? "GoldBrush" : "MutedBrush");
        WeeklyCard.BorderBrush = (Brush)FindResource(weekOn ? "GoldBrush" : "CardBorderBrush");
        WeeklySubText.Text = setOn ? "Off while set time is on" : "On for set days and hours";
        ScheduleStartBox.Text = _config.ScheduleStart;
        ScheduleEndBox.Text = _config.ScheduleEnd;

        ScheduleSummaryText.Text = setOn
            ? $"Every day at {_config.SetTimeAt}"
            : (weekOn ? $"Weekly {_config.ScheduleStart} – {_config.ScheduleEnd}" : "Off");

        if (_config.WeeklyDays == null || _config.WeeklyDays.Length != 7)
            _config.WeeklyDays = new[] { true, true, true, true, true, false, false };

        Button[] dayBtns = { DayBtn0, DayBtn1, DayBtn2, DayBtn3, DayBtn4, DayBtn5, DayBtn6 };
        for (int i = 0; i < 7; i++)
        {
            bool active = _config.WeeklyDays[i];
            dayBtns[i].Background = active
                ? (weekOn ? (Brush)FindResource("GoldGradientBrush") : new SolidColorBrush(Color.FromRgb(74, 70, 62)))
                : new SolidColorBrush(Color.FromRgb(20, 20, 20));
            dayBtns[i].Foreground = active
                ? new SolidColorBrush(Color.FromRgb(10, 10, 10))
                : (Brush)FindResource("MutedBrush");
            dayBtns[i].BorderBrush = new SolidColorBrush(Color.FromRgb(45, 42, 34));
            dayBtns[i].FontWeight = FontWeights.Bold;
        }
    }

    private async void SetTimeToggle_Click(object sender, RoutedEventArgs e)
    {
        bool turningOn = SetTimeToggle.IsChecked == true;
        string? pw = (!turningOn && _config.IsProtectionLocked) ? PromptPassword("Turn Off Schedule", "Enter Master Password to turn off Set Time.") : null;
        if (!turningOn && _config.IsProtectionLocked && pw == null) { BindScheduleUi(); return; }

        _config.SetTimeEnabled = turningOn;
        if (turningOn) _config.ScheduleEnabled = false; // Mutually exclusive
        _config.SetTimeAt = SetTimeAtBox.Text.Trim();
        await PushConfigAsync(pw);
    }

    private async void WeeklyToggle_Click(object sender, RoutedEventArgs e)
    {
        bool turningOn = ScheduleEnabledToggle.IsChecked == true;
        string? pw = (!turningOn && _config.IsProtectionLocked) ? PromptPassword("Turn Off Weekly", "Enter Master Password to turn off Weekly schedule.") : null;
        if (!turningOn && _config.IsProtectionLocked && pw == null) { BindScheduleUi(); return; }

        _config.ScheduleEnabled = turningOn;
        if (turningOn) _config.SetTimeEnabled = false; // Mutually exclusive
        _config.ScheduleStart = ScheduleStartBox.Text.Trim();
        _config.ScheduleEnd = ScheduleEndBox.Text.Trim();
        await PushConfigAsync(pw);
    }

    private async void DayBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || !int.TryParse(btn.Tag?.ToString(), out int idx)) return;
        string? pw = _config.IsProtectionLocked ? PromptPassword("Edit Schedule", "Enter Master Password to edit schedule days.") : null;
        if (_config.IsProtectionLocked && pw == null) return;

        _config.WeeklyDays[idx] = !_config.WeeklyDays[idx];
        await PushConfigAsync(pw);
    }

    private async void SaveSchedule_LostFocus(object sender, RoutedEventArgs e)
    {
        _config.SetTimeAt = SetTimeAtBox.Text.Trim();
        _config.ScheduleStart = ScheduleStartBox.Text.Trim();
        _config.ScheduleEnd = ScheduleEndBox.Text.Trim();
        if (!_config.IsProtectionLocked)
            await PushConfigAsync();
    }

    private void OpenSchedule_Click(object sender, MouseButtonEventArgs e)
    {
        PageHeaderTitle.Text = "S C H E D U L E";
        RulesHubView.Visibility = Visibility.Collapsed;
        BlockedAppsSubView.Visibility = Visibility.Collapsed;
        OfflineAppsSubView.Visibility = Visibility.Collapsed;
        ScheduleSubView.Visibility = Visibility.Visible;
        BindScheduleUi();
        BlockNewAppsToggle.IsChecked = _config.BlockNewInstalledApps;
    }

    private async void BlockNewAppsToggle_Click(object sender, RoutedEventArgs e)
    {
        bool turningOn = BlockNewAppsToggle.IsChecked == true;
        if (!turningOn && _config.IsProtectionLocked)
        {
            string? pw = _config.HasPassword ? PromptPassword("Auto-Block New Apps", "Enter Master Password to turn this off.") : null;
            if (_config.HasPassword && pw == null) { BlockNewAppsToggle.IsChecked = true; return; }
            _config.BlockNewInstalledApps = false;
            await PushConfigAsync(pw);
            return;
        }

        _config.BlockNewInstalledApps = turningOn;
        await PushConfigAsync();
    }

    private void BackToRules_Click(object sender, RoutedEventArgs e)
    {
        PageHeaderTitle.Text = "R U L E S";
        RulesHubView.Visibility = Visibility.Visible;
        BlockedAppsSubView.Visibility = Visibility.Collapsed;
        OfflineAppsSubView.Visibility = Visibility.Collapsed;
        ScheduleSubView.Visibility = Visibility.Collapsed;
    }

    private async void OfflineAppToggle_Click(object sender, RoutedEventArgs e)
    {
        string? pw = _config.IsProtectionLocked ? PromptPassword("Update Offline App", "Enter Master Password to change offline apps.") : null;
        if (_config.IsProtectionLocked && pw == null) { await RefreshStateAsync(); return; }
        await PushConfigAsync(pw);
    }

    private async void SaveSchedule_Click(object sender, RoutedEventArgs e)
    {
        string? pw = _config.IsProtectionLocked ? PromptPassword("Update Schedule", "Enter Master Password to change schedule.") : null;
        if (_config.IsProtectionLocked && pw == null) { await RefreshStateAsync(); return; }
        _config.ScheduleEnabled = ScheduleEnabledToggle.IsChecked == true;
        _config.ScheduleStart = ScheduleStartBox.Text.Trim();
        _config.ScheduleEnd = ScheduleEndBox.Text.Trim();
        await PushConfigAsync(pw);
    }

    private async void RescanApps_Click(object sender, RoutedEventArgs e)
    {
        _config.BlockedApps = InstalledAppScanner.ScanInstalledApps(_config.BlockedApps);
        BindUi();
        await Task.CompletedTask;
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshStateAsync();

    private async void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (_config.IsProtectionLocked)
        {
            new ToggleToastDialog("Protection is ON", "Turn off Protection first before uninstalling ProtectMe.") { Owner = this }.Show();
            return;
        }

        string? pw = string.Empty;
        if (_config.HasPassword)
        {
            pw = PromptPassword("Uninstall ProtectMe", "Enter your Master Password to authorize uninstalling ProtectMe.");
            if (pw == null) return;
        }
        else
        {
            var agree = new GoldAgreeDialog(
                "Uninstall ProtectMe?",
                "This will remove ProtectMe and all blocking rules from this PC.",
                "Uninstall") { Owner = this };
            if (agree.ShowDialog() != true) return;
        }

        if (_serviceRunning)
        {
            var resp = await PipeClient.SendAsync(new PipeRequest { Action = "verify_uninstall", Password = pw });
            if (resp is not { Success: true })
            {
                MessageBox.Show(resp?.Message ?? "Incorrect password. Uninstall denied.", "ProtectMe", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
        }
        else if (_config.HasPassword && !SecurityHelper.VerifyPassword(pw, _config.PasswordHash, _config.PasswordSalt))
        {
            MessageBox.Show("Incorrect password. Uninstall denied.", "ProtectMe", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        MessageBox.Show("Password verified! Now run C:\\Program Files\\ProtectMe\\Uninstall-ProtectMe.ps1 as Administrator to finish uninstalling.", "ProtectMe", MessageBoxButton.OK, MessageBoxImage.Information);
        await RefreshStateAsync();
    }

    private void SwitchTab(int index)
    {
        TopHeader.Visibility = index == 0 ? Visibility.Collapsed : Visibility.Visible;
        PageHeaderTitle.Text = index switch
        {
            1 => "K E Y S",
            2 => "R U L E S",
            3 => "W E B S I T E S",
            _ => "P R O T E C T M E"
        };
        HomePanel.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        PasswordPanel.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        AppsPanel.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        WebsitesPanel.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;

        var gold = (Brush)FindResource("GoldBrush");
        var muted = (Brush)FindResource("MutedBrush");
        NavHome.Foreground = index == 0 ? gold : muted;
        NavPassword.Foreground = index == 1 ? gold : muted;
        NavApps.Foreground = index == 2 ? gold : muted;
        NavWebsites.Foreground = index == 3 ? gold : muted;

        DotHome.Visibility = index == 0 ? Visibility.Visible : Visibility.Hidden;
        DotPassword.Visibility = index == 1 ? Visibility.Visible : Visibility.Hidden;
        DotRules.Visibility = index == 2 ? Visibility.Visible : Visibility.Hidden;
        DotWebsites.Visibility = index == 3 ? Visibility.Visible : Visibility.Hidden;
    }

    private async void OpenPremiumDialog_Click(object sender, RoutedEventArgs e)
    {
        if (_config.IsPremiumActive)
        {
            var confirm = MessageBox.Show(
                "Deactivate Websites Pro on this PC so you can move your license key to a new laptop?",
                "Deactivate This PC",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            var (ok, msg) = await LicenseService.DeactivateAsync(_config.LicenseKey, _config.LicenseInstanceId);
            if (ok)
            {
                _config.IsPremiumActive = false;
                _config.LicenseKey = string.Empty;
                _config.LicenseInstanceId = string.Empty;
                await PushConfigAsync();
            }
            MessageBox.Show(msg, "ProtectMe", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new PremiumDialog(LicenseService.GetTrialDaysRemaining(_config)) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            if (dlg.LicenseActivated)
            {
                _config.IsPremiumActive = true;
                _config.LicenseKey = dlg.ActivatedKey;
                _config.LicenseInstanceId = dlg.ActivatedInstanceId;
                await PushConfigAsync();
            }
            else if (dlg.PromoWeekGranted)
            {
                _config.TrialStartedUtc = DateTime.UtcNow;
                await PushConfigAsync();
            }
        }
    }

    private void NavHome_Click(object sender, RoutedEventArgs e) => SwitchTab(0);
    private void NavPassword_Click(object sender, RoutedEventArgs e) => SwitchTab(1);
    private void NavApps_Click(object sender, RoutedEventArgs e) => SwitchTab(2);
    private async void NavWebsites_Click(object sender, RoutedEventArgs e)
    {
        if (!LicenseService.HasWebsitesAccess(_config))
        {
            var dlg = new PremiumDialog(0) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                if (dlg.LicenseActivated)
                {
                    _config.IsPremiumActive = true;
                    _config.LicenseKey = dlg.ActivatedKey;
                    _config.LicenseInstanceId = dlg.ActivatedInstanceId;
                    await PushConfigAsync();
                    if (!_config.IsPremiumActive && !_config.TrialStartedUtc.HasValue)
        {
            var intro = new WebsitesIntroDialog { Owner = this };
            if (intro.ShowDialog() == true)
            {
                _config.WebsitesIntroShown = true;
                _config.TrialStartedUtc = DateTime.UtcNow;
                await PushConfigAsync();
                SwitchTab(3);
            }
            return;
        }
        SwitchTab(3);
                }
                else if (dlg.PromoWeekGranted)
                {
                    _config.TrialStartedUtc = DateTime.UtcNow;
                    await PushConfigAsync();
                    if (!_config.IsPremiumActive && !_config.TrialStartedUtc.HasValue)
        {
            var intro = new WebsitesIntroDialog { Owner = this };
            if (intro.ShowDialog() == true)
            {
                _config.WebsitesIntroShown = true;
                _config.TrialStartedUtc = DateTime.UtcNow;
                await PushConfigAsync();
                SwitchTab(3);
            }
            return;
        }
        SwitchTab(3);
                }
            }
            return;
        }
        if (!_config.IsPremiumActive && !_config.TrialStartedUtc.HasValue)
        {
            var intro = new WebsitesIntroDialog { Owner = this };
            if (intro.ShowDialog() == true)
            {
                _config.WebsitesIntroShown = true;
                _config.TrialStartedUtc = DateTime.UtcNow;
                await PushConfigAsync();
                SwitchTab(3);
            }
            return;
        }
        SwitchTab(3);
    }
}

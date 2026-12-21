using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using AForge.Video;
using AForge.Video.DirectShow;
using ZXing;
using ZXing.Windows.Compatibility;

namespace ProtectMe.App;

public partial class WebcamScannerDialog : Window
{
    private FilterInfoCollection? _cameras;
    private VideoCaptureDevice? _videoSource;
    private readonly BarcodeReader _reader;
    private readonly bool _requireConfirmTwice;
    private string? _firstScan;
    private DateTime _lastDecodeUtc = DateTime.MinValue;
    private DateTime _firstScanUtc = DateTime.MinValue;
    private bool _finished;

    public string? ScannedValue { get; private set; }

    public WebcamScannerDialog(string title, string hint, string? filterType = null, bool requireConfirmTwice = false)
    {
        InitializeComponent();
        TitleText.Text = title;
        HintText.Text = hint;
        _requireConfirmTwice = requireConfirmTwice;

        _reader = new BarcodeReader
        {
            AutoRotate = true,
            Options = new ZXing.Common.DecodingOptions
            {
                TryHarder = true,
                PossibleFormats = filterType switch
                {
                    "QR" => new List<BarcodeFormat> { BarcodeFormat.QR_CODE },
                    "Barcode" => new List<BarcodeFormat>
                    {
                        BarcodeFormat.EAN_13, BarcodeFormat.EAN_8, BarcodeFormat.UPC_A, BarcodeFormat.UPC_E,
                        BarcodeFormat.CODE_128, BarcodeFormat.CODE_39, BarcodeFormat.ITF, BarcodeFormat.CODABAR
                    },
                    _ => new List<BarcodeFormat>
                    {
                        BarcodeFormat.QR_CODE, BarcodeFormat.EAN_13, BarcodeFormat.EAN_8,
                        BarcodeFormat.UPC_A, BarcodeFormat.UPC_E, BarcodeFormat.CODE_128, BarcodeFormat.CODE_39
                    }
                }
            }
        };

        Loaded += (_, _) => InitCameras();
        Closed += (_, _) => StopCamera();
    }

    private void InitCameras()
    {
        try
        {
            _cameras = new FilterInfoCollection(FilterCategory.VideoInputDevice);
            if (_cameras.Count == 0)
            {
                CameraErrorText.Text = "No webcam detected. Plug in a USB webcam or enable your built-in camera.";
                return;
            }
            if (_cameras.Count > 1)
            {
                CameraSelector.Visibility = Visibility.Visible;
                foreach (FilterInfo cam in _cameras) CameraSelector.Items.Add(cam.Name);
                CameraSelector.SelectedIndex = 0;
            }
            else
            {
                StartCamera(0);
            }
        }
        catch (Exception ex)
        {
            CameraErrorText.Text = "Could not access webcam: " + ex.Message;
        }
    }

    private void CameraSelector_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (CameraSelector.SelectedIndex >= 0)
            StartCamera(CameraSelector.SelectedIndex);
    }

    private void StartCamera(int index)
    {
        StopCamera();
        if (_cameras == null || index < 0 || index >= _cameras.Count) return;

        _videoSource = new VideoCaptureDevice(_cameras[index].MonikerString);
        _videoSource.NewFrame += VideoSource_NewFrame;
        _videoSource.Start();
        CameraErrorText.Visibility = Visibility.Collapsed;
    }

    private void VideoSource_NewFrame(object sender, NewFrameEventArgs eventArgs)
    {
        if (_finished) return;
        try
        {
            using var bmp = (Bitmap)eventArgs.Frame.Clone();
            var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Bmp);
            ms.Position = 0;

            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.StreamSource = ms;
            bi.EndInit();
            bi.Freeze();

            Dispatcher.BeginInvoke(() => PreviewImage.Source = bi);

            if ((DateTime.UtcNow - _lastDecodeUtc).TotalMilliseconds < 250) return;
            _lastDecodeUtc = DateTime.UtcNow;

            var result = _reader.Decode(bmp);
            if (result == null || string.IsNullOrWhiteSpace(result.Text)) return;

            string text = result.Text.Trim();
            Dispatcher.BeginInvoke(() => HandleDecoded(text));
        }
        catch { }
    }

    private void HandleDecoded(string text)
    {
        if (_finished) return;

        if (!_requireConfirmTwice)
        {
            _finished = true;
            ScannedValue = text;
            StopCamera();
            DialogResult = true;
            Close();
            return;
        }

        if (_firstScan == null)
        {
            _firstScan = text;
            _firstScanUtc = DateTime.UtcNow;
            StatusText.Text = "✓ First scan captured! Move away briefly, then scan the same code again to confirm.";
            return;
        }

        // Wait 1.2s between 1st and 2nd scan so a single hold doesn't double-trigger
        if ((DateTime.UtcNow - _firstScanUtc).TotalSeconds < 1.2) return;

        if (string.Equals(_firstScan, text, StringComparison.Ordinal))
        {
            _finished = true;
            ScannedValue = text;
            StopCamera();
            DialogResult = true;
            Close();
        }
        else
        {
            _firstScan = null;
            StatusText.Text = "Codes didn't match — scan your code again from step 1.";
        }
    }

    private void StopCamera()
    {
        try
        {
            if (_videoSource != null)
            {
                _videoSource.NewFrame -= VideoSource_NewFrame;
                if (_videoSource.IsRunning) _videoSource.SignalToStop();
                _videoSource = null;
            }
        }
        catch { }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        _finished = true;
        StopCamera();
        DialogResult = false;
        Close();
    }

    public static void SaveQrCodePng(string content, string filePath)
    {
        var writer = new BarcodeWriter
        {
            Format = BarcodeFormat.QR_CODE,
            Options = new ZXing.Common.EncodingOptions { Width = 512, Height = 512, Margin = 2 }
        };
        using var bmp = writer.Write(content);
        bmp.Save(filePath, ImageFormat.Png);
    }
}

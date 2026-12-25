using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ProtectMe.App;

/// <summary>
/// Exact WPF port of Android ProtectMe's GoldAmbience.kt:
/// breathing gold glow + 9s rotating gold halo + 14 rising gold dust particles.
/// Draws nothing when IsActive is false.
/// </summary>
public sealed class GoldAmbienceCanvas : Canvas
{
    private sealed class DustParticle
    {
        public double XNorm;
        public double StartPhase;
        public double DurationSec;
        public double Size;
        public Ellipse Halo = null!;
        public Ellipse Core = null!;
    }

    private readonly List<DustParticle> _dust = new();
    private readonly DispatcherTimer _timer;
    private readonly Ellipse _rotatingHalo;
    private readonly RotateTransform _haloRotate = new();
    private DateTime _startUtc = DateTime.UtcNow;
    private bool _active;

    public GoldAmbienceCanvas()
    {
        IsHitTestVisible = false;
        ClipToBounds = false;

        // Rotating gold halo (9s full spin, soft blur)
        _rotatingHalo = new Ellipse
        {
            StrokeThickness = 12,
            Opacity = 0,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = _haloRotate,
            Effect = new BlurEffect { Radius = 14 },
            Stroke = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1),
                GradientStops = new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb(0, 240, 214, 140), 0.0),
                    new GradientStop(Color.FromArgb(95, 240, 214, 140), 0.22),
                    new GradientStop(Color.FromArgb(0, 212, 175, 55), 0.45),
                    new GradientStop(Color.FromArgb(75, 212, 175, 55), 0.72),
                    new GradientStop(Color.FromArgb(0, 212, 175, 55), 1.0)
                }
            }
        };
        Children.Add(_rotatingHalo);

        // 14 rising gold dust particles (exact seed 7 from Android GoldAmbience.kt)
        var rng = new Random(7);
        for (int i = 0; i < 14; i++)
        {
            double sz = 3.0;
            var halo = new Ellipse
            {
                Width = sz * 4.4,
                Height = sz * 4.4,
                Fill = new SolidColorBrush(Color.FromRgb(212, 175, 55)),
                Opacity = 0
            };
            var core = new Ellipse
            {
                Width = sz,
                Height = sz,
                Fill = new SolidColorBrush(Color.FromRgb(243, 217, 139)),
                Opacity = 0
            };
            Children.Add(halo);
            Children.Add(core);
            _dust.Add(new DustParticle
            {
                XNorm = rng.NextDouble() * 2.0 - 1.0,
                StartPhase = rng.NextDouble(),
                DurationSec = 5.0 + rng.NextDouble() * 3.0,
                Size = sz,
                Halo = halo,
                Core = core
            });
        }

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += Tick;
    }

    public void SetActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        if (active)
        {
            _startUtc = DateTime.UtcNow;
            _rotatingHalo.Opacity = 1;
            _timer.Start();
        }
        else
        {
            _timer.Stop();
            _rotatingHalo.Opacity = 0;
            foreach (var d in _dust)
            {
                d.Halo.Opacity = 0;
                d.Core.Opacity = 0;
            }
        }
    }

    private void Tick(object? sender, EventArgs e)
    {
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : Height;
        if (double.IsNaN(w) || double.IsNaN(h) || w <= 0 || h <= 0) return;

        double sec = (DateTime.UtcNow - _startUtc).TotalSeconds;

        // 9-second rotating halo
        double haloDia = Math.Min(w, h) * 0.80;
        _rotatingHalo.Width = haloDia;
        _rotatingHalo.Height = haloDia;
        SetLeft(_rotatingHalo, (w - haloDia) / 2.0);
        SetTop(_rotatingHalo, (h - haloDia) / 2.0);
        _haloRotate.Angle = (sec / 9.0 * 360.0) % 360.0;

        // 14 rising gold dust particles
        double spreadX = w * 0.36;
        double travelY = h * 0.70;
        foreach (var d in _dust)
        {
            double t = ((sec / d.DurationSec) + d.StartPhase) % 1.0;
            double y = h * 0.85 - t * travelY;
            double x = w / 2.0 + d.XNorm * spreadX;
            double a = t < 0.2 ? t / 0.2 : (t > 0.7 ? (1.0 - t) / 0.3 : 1.0);
            a = Math.Clamp(a, 0.0, 1.0);

            d.Halo.Opacity = 0.25 * a;
            SetLeft(d.Halo, x - d.Halo.Width / 2.0);
            SetTop(d.Halo, y - d.Halo.Height / 2.0);

            d.Core.Opacity = a;
            SetLeft(d.Core, x - d.Core.Width / 2.0);
            SetTop(d.Core, y - d.Core.Height / 2.0);
        }
    }
}

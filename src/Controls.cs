using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace ThunderControl
{
    /// <summary>
    /// Smooth animated modern pill toggle switch.
    /// </summary>
    public sealed class ModernToggle : UserControl
    {
        private readonly Border _track;
        private readonly Ellipse _thumb;
        private readonly TranslateTransform _shift;
        private bool _isChecked;

        public event Action<bool> Toggled;

        public bool IsChecked
        {
            get { return _isChecked; }
            set
            {
                if (_isChecked == value) return;
                _isChecked = value;
                UpdateVisual(true);
            }
        }

        public void SetCheckedSilent(bool value)
        {
            _isChecked = value;
            UpdateVisual(false);
        }

        public Color AccentColor { get; set; }

        public ModernToggle()
        {
            AccentColor = Theme.CyanColor;
            Width = 46;
            Height = 25;
            Cursor = Cursors.Hand;

            _track = new Border
            {
                Width = 46,
                Height = 25,
                CornerRadius = new CornerRadius(12.5),
                BorderThickness = new Thickness(1),
                BorderBrush = Theme.BorderStrong,
                Background = Theme.BgInput
            };

            _shift = new TranslateTransform(3, 0);
            _thumb = new Ellipse
            {
                Width = 17,
                Height = 17,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Fill = Theme.TextSecondary,
                RenderTransform = _shift
            };

            _track.Child = _thumb;
            Content = _track;

            MouseLeftButtonUp += (s, e) =>
            {
                IsChecked = !IsChecked;
                var h = Toggled;
                if (h != null) h(_isChecked);
            };
        }

        private void UpdateVisual(bool animate)
        {
            double targetX = _isChecked ? 24 : 3;
            _track.Background = _isChecked ? Theme.AlphaBrush(AccentColor, 220) : Theme.BgInput;
            _track.BorderBrush = _isChecked ? new SolidColorBrush(AccentColor) : Theme.BorderStrong;
            _thumb.Fill = _isChecked ? Brushes.White : Theme.TextSecondary;

            if (animate)
            {
                var anim = new DoubleAnimation(targetX, TimeSpan.FromMilliseconds(140))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                };
                _shift.BeginAnimation(TranslateTransform.XProperty, anim);
            }
            else
            {
                _shift.BeginAnimation(TranslateTransform.XProperty, null);
                _shift.X = targetX;
            }
        }
    }

    /// <summary>
    /// Crisp vector circular gauge for temperature / usage metrics.
    /// </summary>
    public sealed class RingGauge : UserControl
    {
        private readonly Path _arcPath;
        private readonly TextBlock _valText;
        private readonly TextBlock _unitText;
        private readonly TextBlock _labelText;
        private readonly TextBlock _subText;
        private readonly double _size;
        private readonly double _stroke;
        private Color _accent = Theme.CyanColor;

        public RingGauge(string label, string unit, double size = 128, double stroke = 9)
        {
            _size = size;
            _stroke = stroke;
            Width = size;
            Height = size + 24;

            var root = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var canvas = new Grid { Width = size, Height = size };

            // Track ring
            var track = new Path
            {
                Stroke = Theme.AlphaBrush(Theme.BorderStrongColor, 140),
                StrokeThickness = stroke,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Data = BuildArcGeometry(size / 2, size / 2, (size - stroke) / 2, 135, 405)
            };
            canvas.Children.Add(track);

            // Active arc
            _arcPath = new Path
            {
                Stroke = new SolidColorBrush(_accent),
                StrokeThickness = stroke,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Data = BuildArcGeometry(size / 2, size / 2, (size - stroke) / 2, 135, 136)
            };
            canvas.Children.Add(_arcPath);

            // Center text
            var center = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 0)
            };
            var numRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            _valText = new TextBlock
            {
                Text = "--",
                FontFamily = Theme.UiFont,
                FontSize = size * 0.24,
                FontWeight = FontWeights.Bold,
                Foreground = Theme.TextPrimary
            };
            _unitText = new TextBlock
            {
                Text = unit,
                FontFamily = Theme.UiFont,
                FontSize = size * 0.11,
                Foreground = Theme.TextSecondary,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(2, size * 0.04, 0, 0)
            };
            numRow.Children.Add(_valText);
            numRow.Children.Add(_unitText);

            _subText = new TextBlock
            {
                Text = "",
                FontFamily = Theme.UiFont,
                FontSize = 11,
                Foreground = Theme.TextMuted,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 1, 0, 0)
            };
            center.Children.Add(numRow);
            center.Children.Add(_subText);
            canvas.Children.Add(center);

            _labelText = new TextBlock
            {
                Text = label,
                FontFamily = Theme.UiFont,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.TextSecondary,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0)
            };

            root.Children.Add(canvas);
            root.Children.Add(_labelText);
            Content = root;
        }

        public void SetValue(double value, double max, string displayValue, string subText, Color accentColor)
        {
            double pct = max > 0 ? Math.Max(0, Math.Min(1, value / max)) : 0;
            double sweep = Math.Max(1.0, pct * 270.0);
            _accent = accentColor;
            _arcPath.Stroke = new SolidColorBrush(accentColor);
            _arcPath.Data = BuildArcGeometry(_size / 2, _size / 2, (_size - _stroke) / 2, 135, 135 + sweep);
            _valText.Text = displayValue;
            _subText.Text = subText ?? "";
        }

        private static Geometry BuildArcGeometry(double cx, double cy, double r, double startDeg, double endDeg)
        {
            double sRad = startDeg * Math.PI / 180.0;
            double eRad = endDeg * Math.PI / 180.0;
            var startPt = new Point(cx + r * Math.Cos(sRad), cy + r * Math.Sin(sRad));
            var endPt = new Point(cx + r * Math.Cos(eRad), cy + r * Math.Sin(eRad));
            bool isLarge = (endDeg - startDeg) > 180.0;
            var fig = new PathFigure { StartPoint = startPt, IsClosed = false };
            fig.Segments.Add(new ArcSegment(endPt, new Size(r, r), 0, isLarge, SweepDirection.Clockwise, true));
            var g = new PathGeometry();
            g.Figures.Add(fig);
            return g;
        }
    }

    /// <summary>
    /// Lightweight rolling sparkline chart with translucent gradient fill.
    /// </summary>
    public sealed class SparklineChart : UserControl
    {
        private readonly Queue<double> _samples = new Queue<double>();
        private readonly int _capacity;
        private readonly double _maxVal;
        private readonly Color _color;
        private readonly Polyline _line;
        private readonly Polygon _fill;
        private readonly Canvas _canvas;

        public SparklineChart(Color color, double maxVal = 100, int capacity = 48, double height = 64)
        {
            _color = color;
            _maxVal = maxVal;
            _capacity = capacity;
            Height = height;
            MinWidth = 120;

            _canvas = new Canvas { ClipToBounds = true };

            var fillBrush = new LinearGradientBrush(
                Color.FromArgb(80, color.R, color.G, color.B),
                Color.FromArgb(0, color.R, color.G, color.B),
                new Point(0, 0), new Point(0, 1));
            fillBrush.Freeze();

            _fill = new Polygon { Fill = fillBrush };
            _line = new Polyline
            {
                Stroke = new SolidColorBrush(color),
                StrokeThickness = 2,
                StrokeLineJoin = PenLineJoin.Round
            };

            _canvas.Children.Add(_fill);
            _canvas.Children.Add(_line);
            Content = _canvas;

            for (int i = 0; i < capacity; i++) _samples.Enqueue(0);
            SizeChanged += (s, e) => Redraw();
        }

        public void Push(double val)
        {
            if (_samples.Count >= _capacity) _samples.Dequeue();
            _samples.Enqueue(Math.Max(0, Math.Min(_maxVal, val)));
            Redraw();
        }

        private void Redraw()
        {
            double w = _canvas.ActualWidth;
            double h = _canvas.ActualHeight;
            if (w <= 2 || h <= 2) return;

            var pts = new PointCollection(_samples.Count);
            var polyPts = new PointCollection(_samples.Count + 2);
            int i = 0;
            double stepX = w / Math.Max(1, _capacity - 1);

            polyPts.Add(new Point(0, h));
            foreach (var v in _samples)
            {
                double x = i * stepX;
                double y = h - 3 - (v / _maxVal) * (h - 6);
                var pt = new Point(x, y);
                pts.Add(pt);
                polyPts.Add(pt);
                i++;
            }
            polyPts.Add(new Point((i - 1) * stepX, h));

            _line.Points = pts;
            _fill.Points = polyPts;
        }
    }

    /// <summary>
    /// Interactive draggable 8-point fan curve editor.
    /// Shows real-time temperature marker line and smooth polygon fill.
    /// </summary>
    public sealed class FanCurveEditor : Border
    {
        private const double PadL = 42, PadR = 18, PadT = 16, PadB = 30;
        private const int MinTemp = 30, MaxTemp = 100;

        private readonly Canvas _canvas = new Canvas { Background = Brushes.Transparent, ClipToBounds = true };
        private int[] _temps = { 40, 50, 60, 68, 75, 82, 88, 95 };
        private int[] _speeds = { 30, 30, 40, 50, 60, 75, 88, 100 };
        private int _dragIndex = -1;
        private int _liveTemp;
        private Color _accent = Theme.CyanColor;

        public event Action<int[]> SpeedsChanged;

        public FanCurveEditor()
        {
            Background = Theme.BgInput;
            BorderBrush = Theme.Border;
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(10);
            Height = 250;
            Child = _canvas;

            _canvas.SizeChanged += (s, e) => Redraw();
            _canvas.MouseLeftButtonDown += OnDown;
            _canvas.MouseMove += OnMove;
            _canvas.MouseLeftButtonUp += OnUp;
            _canvas.MouseLeave += OnUp;
        }

        public void SetCurve(int[] temps, int[] speeds, Color accent)
        {
            _temps = temps;
            _speeds = speeds;
            _accent = accent;
            Redraw();
        }

        public void SetLiveTemp(int tempC)
        {
            if (_liveTemp == tempC) return;
            _liveTemp = tempC;
            Redraw();
        }

        private double PlotW { get { return Math.Max(40, _canvas.ActualWidth - PadL - PadR); } }
        private double PlotH { get { return Math.Max(40, _canvas.ActualHeight - PadT - PadB); } }

        private double TempToX(double t) { return PadL + (t - MinTemp) / (MaxTemp - MinTemp) * PlotW; }
        private double SpeedToY(double s) { return PadT + (1.0 - s / 100.0) * PlotH; }
        private int YToSpeed(double y)
        {
            double pct = (1.0 - (y - PadT) / PlotH) * 100.0;
            return Math.Max(0, Math.Min(100, (int)Math.Round(pct)));
        }

        private void OnDown(object sender, MouseButtonEventArgs e)
        {
            var pt = e.GetPosition(_canvas);
            int best = -1;
            double bestDist = 20;
            for (int i = 0; i < _temps.Length; i++)
            {
                double dx = TempToX(_temps[i]) - pt.X;
                double dy = SpeedToY(_speeds[i]) - pt.Y;
                double d = Math.Sqrt(dx * dx + dy * dy);
                if (d < bestDist) { bestDist = d; best = i; }
            }
            if (best >= 0)
            {
                _dragIndex = best;
                _canvas.CaptureMouse();
                e.Handled = true;
            }
        }

        private void OnMove(object sender, MouseEventArgs e)
        {
            if (_dragIndex < 0) return;
            var pt = e.GetPosition(_canvas);
            int newSpeed = YToSpeed(pt.Y);
            // Keep curve monotonic non-decreasing for thermal safety
            if (_dragIndex > 0 && newSpeed < _speeds[_dragIndex - 1]) newSpeed = _speeds[_dragIndex - 1];
            if (_dragIndex < _speeds.Length - 1 && newSpeed > _speeds[_dragIndex + 1]) newSpeed = _speeds[_dragIndex + 1];

            if (_speeds[_dragIndex] != newSpeed)
            {
                _speeds[_dragIndex] = newSpeed;
                Redraw();
                var h = SpeedsChanged;
                if (h != null) h(_speeds);
            }
        }

        private void OnUp(object sender, MouseEventArgs e)
        {
            if (_dragIndex >= 0)
            {
                _dragIndex = -1;
                _canvas.ReleaseMouseCapture();
            }
        }

        public void Redraw()
        {
            _canvas.Children.Clear();
            if (_canvas.ActualWidth < 60 || _canvas.ActualHeight < 60) return;

            // Grid lines (speed 0..100 step 25)
            for (int sp = 0; sp <= 100; sp += 25)
            {
                double y = SpeedToY(sp);
                _canvas.Children.Add(new Line
                {
                    X1 = PadL, X2 = PadL + PlotW, Y1 = y, Y2 = y,
                    Stroke = Theme.AlphaBrush(Theme.BorderColor, 180),
                    StrokeThickness = 1,
                    StrokeDashArray = sp == 0 ? null : new DoubleCollection { 3, 4 }
                });
                var lbl = new TextBlock
                {
                    Text = sp + "%",
                    FontSize = 10,
                    Foreground = Theme.TextMuted,
                    FontFamily = Theme.MonoFont
                };
                Canvas.SetLeft(lbl, 6);
                Canvas.SetTop(lbl, y - 7);
                _canvas.Children.Add(lbl);
            }

            // Grid lines (temp 30..100 step 10)
            for (int t = MinTemp; t <= MaxTemp; t += 10)
            {
                double x = TempToX(t);
                _canvas.Children.Add(new Line
                {
                    X1 = x, X2 = x, Y1 = PadT, Y2 = PadT + PlotH,
                    Stroke = Theme.AlphaBrush(Theme.BorderColor, 130),
                    StrokeThickness = 1
                });
                var lbl = new TextBlock
                {
                    Text = t + "°",
                    FontSize = 10,
                    Foreground = Theme.TextMuted,
                    FontFamily = Theme.MonoFont
                };
                Canvas.SetLeft(lbl, x - 9);
                Canvas.SetTop(lbl, PadT + PlotH + 6);
                _canvas.Children.Add(lbl);
            }

            // Live temperature vertical indicator
            if (_liveTemp > 0)
            {
                double clamped = Math.Max(MinTemp, Math.Min(MaxTemp, _liveTemp));
                double lx = TempToX(clamped);
                _canvas.Children.Add(new Line
                {
                    X1 = lx, X2 = lx, Y1 = PadT, Y2 = PadT + PlotH,
                    Stroke = Theme.AlphaBrush(Theme.TempColor(_liveTemp), 180),
                    StrokeThickness = 2,
                    StrokeDashArray = new DoubleCollection { 4, 3 }
                });
                var tag = new TextBlock
                {
                    Text = _liveTemp + "°C",
                    FontSize = 10,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Theme.TempColor(_liveTemp)),
                    FontFamily = Theme.MonoFont
                };
                Canvas.SetLeft(tag, Math.Min(PadL + PlotW - 28, Math.Max(PadL, lx - 12)));
                Canvas.SetTop(tag, 2);
                _canvas.Children.Add(tag);
            }

            // Fill + Curve line
            var fillPts = new PointCollection();
            var linePts = new PointCollection();
            fillPts.Add(new Point(TempToX(_temps[0]), SpeedToY(0)));
            for (int i = 0; i < _temps.Length; i++)
            {
                var pt = new Point(TempToX(_temps[i]), SpeedToY(_speeds[i]));
                fillPts.Add(pt);
                linePts.Add(pt);
            }
            fillPts.Add(new Point(TempToX(_temps[_temps.Length - 1]), SpeedToY(0)));

            var grad = new LinearGradientBrush(
                Color.FromArgb(75, _accent.R, _accent.G, _accent.B),
                Color.FromArgb(0, _accent.R, _accent.G, _accent.B),
                new Point(0, 0), new Point(0, 1));
            _canvas.Children.Add(new Polygon { Points = fillPts, Fill = grad });
            _canvas.Children.Add(new Polyline
            {
                Points = linePts,
                Stroke = new SolidColorBrush(_accent),
                StrokeThickness = 2.5,
                StrokeLineJoin = PenLineJoin.Round
            });

            // Control nodes
            for (int i = 0; i < _temps.Length; i++)
            {
                double x = TempToX(_temps[i]);
                double y = SpeedToY(_speeds[i]);
                var dot = new Ellipse
                {
                    Width = 14,
                    Height = 14,
                    Fill = _dragIndex == i ? Brushes.White : Theme.BgBase,
                    Stroke = new SolidColorBrush(_accent),
                    StrokeThickness = 2.5,
                    Cursor = Cursors.SizeNS
                };
                Canvas.SetLeft(dot, x - 7);
                Canvas.SetTop(dot, y - 7);
                _canvas.Children.Add(dot);

                var valLbl = new TextBlock
                {
                    Text = _speeds[i].ToString(),
                    FontSize = 10,
                    Foreground = Theme.TextSecondary,
                    FontFamily = Theme.MonoFont
                };
                Canvas.SetLeft(valLbl, x - 8);
                Canvas.SetTop(valLbl, y > PadT + 20 ? y - 22 : y + 10);
                _canvas.Children.Add(valLbl);
            }
        }
    }

    /// <summary>
    /// Helper factory methods for sleek consistent cards, buttons, and section headers.
    /// </summary>
    public static class UiFactory
    {
        public static Border MakeCard(UIElement child, Thickness? padding = null, Thickness? margin = null)
        {
            return new Border
            {
                Background = Theme.BgCard,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = padding ?? new Thickness(16),
                Margin = margin ?? new Thickness(0),
                Child = child
            };
        }

        public static Border MakeButton(string text, Color accent, Action onClick, bool filled = false)
        {
            var tb = new TextBlock
            {
                Text = text,
                FontFamily = Theme.UiFont,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = filled ? Brushes.White : new SolidColorBrush(accent),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var normalBg = filled ? Theme.AlphaBrush(accent, 215) : Theme.AlphaBrush(accent, 28);
            var hoverBg = filled ? new SolidColorBrush(accent) : Theme.AlphaBrush(accent, 58);

            var b = new Border
            {
                Background = normalBg,
                BorderBrush = Theme.AlphaBrush(accent, filled ? (byte)255 : (byte)110),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 7, 14, 7),
                Cursor = Cursors.Hand,
                Child = tb
            };
            b.MouseEnter += (s, e) => b.Background = hoverBg;
            b.MouseLeave += (s, e) => b.Background = normalBg;
            b.MouseLeftButtonUp += (s, e) => { if (onClick != null) onClick(); };
            return b;
        }

        public static TextBlock MakeTitle(string text, double size = 20)
        {
            return new TextBlock
            {
                Text = text,
                FontFamily = Theme.UiFont,
                FontSize = size,
                FontWeight = FontWeights.Bold,
                Foreground = Theme.TextPrimary
            };
        }

        public static TextBlock MakeSub(string text, double size = 12)
        {
            return new TextBlock
            {
                Text = text,
                FontFamily = Theme.UiFont,
                FontSize = size,
                Foreground = Theme.TextSecondary,
                TextWrapping = TextWrapping.Wrap
            };
        }

        public static Border MakeSettingRow(string title, string description, UIElement rightControl, bool topMargin = false)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            left.Children.Add(new TextBlock
            {
                Text = title,
                FontFamily = Theme.UiFont,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.TextPrimary
            });
            if (!string.IsNullOrEmpty(description))
            {
                left.Children.Add(new TextBlock
                {
                    Text = description,
                    FontFamily = Theme.UiFont,
                    FontSize = 11.5,
                    Foreground = Theme.TextSecondary,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 3, 0, 0)
                });
            }
            Grid.SetColumn(left, 0);
            grid.Children.Add(left);

            var rWrap = new ContentPresenter { Content = rightControl, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(rWrap, 1);
            grid.Children.Add(rWrap);

            return new Border
            {
                Background = Theme.BgInput,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 11, 14, 11),
                Margin = new Thickness(0, topMargin ? 10 : 0, 0, 0),
                Child = grid
            };
        }

        public static System.Windows.Shapes.Path MakeIcon(string data, Brush brush, double size = 16)
        {
            return new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(data),
                Fill = brush,
                Stretch = Stretch.Uniform,
                Width = size,
                Height = size,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
        }

        private static Style _darkScrollBarStyle;

        public static Style CreateDarkScrollBarStyle()
        {
            if (_darkScrollBarStyle != null) return _darkScrollBarStyle;

            const string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>" +
                "<Setter Property='SnapsToDevicePixels' Value='true'/>" +
                "<Setter Property='OverridesDefaultStyle' Value='true'/>" +
                "<Setter Property='Background' Value='Transparent'/>" +
                "<Setter Property='Width' Value='10'/>" +
                "<Setter Property='MinWidth' Value='10'/>" +
                "<Setter Property='Margin' Value='0,6,3,6'/>" +
                "<Setter Property='Template'><Setter.Value>" +
                "<ControlTemplate TargetType='ScrollBar'>" +
                "<Grid Background='Transparent'>" +
                "<Border x:Name='TrackBg' Width='6' CornerRadius='3' HorizontalAlignment='Center' Background='Transparent'/>" +
                "<Track x:Name='PART_Track' IsDirectionReversed='true'>" +
                "<Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageUpCommand' Focusable='False' IsTabStop='False'>" +
                "<RepeatButton.Template><ControlTemplate TargetType='RepeatButton'>" +
                "<Border Background='Transparent'/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>" +
                "<Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageDownCommand' Focusable='False' IsTabStop='False'>" +
                "<RepeatButton.Template><ControlTemplate TargetType='RepeatButton'>" +
                "<Border Background='Transparent'/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.IncreaseRepeatButton>" +
                "<Track.Thumb><Thumb Cursor='Hand'><Thumb.Template><ControlTemplate TargetType='Thumb'>" +
                "<Border Background='Transparent'>" +
                "<Border x:Name='ThumbPill' Width='4' CornerRadius='2' HorizontalAlignment='Center' Background='#994E6688'/>" +
                "</Border>" +
                "<ControlTemplate.Triggers>" +
                "<Trigger Property='IsMouseOver' Value='true'>" +
                "<Setter TargetName='ThumbPill' Property='Width' Value='6'/>" +
                "<Setter TargetName='ThumbPill' Property='CornerRadius' Value='3'/>" +
                "<Setter TargetName='ThumbPill' Property='Background' Value='#CC00D4FF'/>" +
                "</Trigger>" +
                "<Trigger Property='IsDragging' Value='true'>" +
                "<Setter TargetName='ThumbPill' Property='Width' Value='6'/>" +
                "<Setter TargetName='ThumbPill' Property='CornerRadius' Value='3'/>" +
                "<Setter TargetName='ThumbPill' Property='Background' Value='#FF00D4FF'/>" +
                "</Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate></Thumb.Template></Thumb></Track.Thumb>" +
                "</Track></Grid>" +
                "<ControlTemplate.Triggers>" +
                "<Trigger Property='IsMouseOver' Value='true'>" +
                "<Setter TargetName='TrackBg' Property='Background' Value='#382F405C'/>" +
                "</Trigger>" +
                "<Trigger Property='IsEnabled' Value='false'>" +
                "<Setter Property='Opacity' Value='0.35'/>" +
                "</Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate></Setter.Value></Setter>" +
                "<Style.Triggers>" +
                "<Trigger Property='Orientation' Value='Horizontal'>" +
                "<Setter Property='Width' Value='Auto'/>" +
                "<Setter Property='MinWidth' Value='0'/>" +
                "<Setter Property='Height' Value='10'/>" +
                "<Setter Property='MinHeight' Value='10'/>" +
                "<Setter Property='Margin' Value='6,0,6,3'/>" +
                "<Setter Property='Template'><Setter.Value>" +
                "<ControlTemplate TargetType='ScrollBar'>" +
                "<Grid Background='Transparent'>" +
                "<Border x:Name='TrackBgH' Height='6' CornerRadius='3' VerticalAlignment='Center' Background='Transparent'/>" +
                "<Track x:Name='PART_Track' IsDirectionReversed='false'>" +
                "<Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageLeftCommand' Focusable='False' IsTabStop='False'>" +
                "<RepeatButton.Template><ControlTemplate TargetType='RepeatButton'>" +
                "<Border Background='Transparent'/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>" +
                "<Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageRightCommand' Focusable='False' IsTabStop='False'>" +
                "<RepeatButton.Template><ControlTemplate TargetType='RepeatButton'>" +
                "<Border Background='Transparent'/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.IncreaseRepeatButton>" +
                "<Track.Thumb><Thumb Cursor='Hand'><Thumb.Template><ControlTemplate TargetType='Thumb'>" +
                "<Border Background='Transparent'>" +
                "<Border x:Name='ThumbPillH' Height='4' CornerRadius='2' VerticalAlignment='Center' Background='#994E6688'/>" +
                "</Border>" +
                "<ControlTemplate.Triggers>" +
                "<Trigger Property='IsMouseOver' Value='true'>" +
                "<Setter TargetName='ThumbPillH' Property='Height' Value='6'/>" +
                "<Setter TargetName='ThumbPillH' Property='CornerRadius' Value='3'/>" +
                "<Setter TargetName='ThumbPillH' Property='Background' Value='#CC00D4FF'/>" +
                "</Trigger>" +
                "<Trigger Property='IsDragging' Value='true'>" +
                "<Setter TargetName='ThumbPillH' Property='Height' Value='6'/>" +
                "<Setter TargetName='ThumbPillH' Property='CornerRadius' Value='3'/>" +
                "<Setter TargetName='ThumbPillH' Property='Background' Value='#FF00D4FF'/>" +
                "</Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate></Thumb.Template></Thumb></Track.Thumb>" +
                "</Track></Grid>" +
                "<ControlTemplate.Triggers>" +
                "<Trigger Property='IsMouseOver' Value='true'>" +
                "<Setter TargetName='TrackBgH' Property='Background' Value='#382F405C'/>" +
                "</Trigger>" +
                "<Trigger Property='IsEnabled' Value='false'>" +
                "<Setter Property='Opacity' Value='0.35'/>" +
                "</Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate></Setter.Value></Setter>" +
                "</Trigger>" +
                "</Style.Triggers>" +
                "</Style>";

            var style = (Style)System.Windows.Markup.XamlReader.Parse(xaml);
            style.Seal();
            _darkScrollBarStyle = style;
            return style;
        }
    }
}

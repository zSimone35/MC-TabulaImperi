using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace TabulaImperi;

public partial class Workspace
{
    private sealed class MetricChart : FrameworkElement
    {
        internal static readonly Brush CpuColor = Brush("Accent");
        internal static readonly Brush RamColor = Brush("ChartRam");
        private static readonly Typeface Font = new("Segoe UI");
        private const double Side = 48;
        private const double GiB = 1L << 30;
        private Sample[] samples = [];
        private bool active;

        internal MetricChart()
        {
            Height = 178;
            AutomationProperties.SetName(this, T("Java CPU percentage and process RAM in GiB by local time",
                "Percentuale CPU e RAM del processo Java in GiB per ora locale"));
        }

        internal FrameworkElement Legend()
        {
            static FrameworkElement Key(string label, Brush color, bool dashed)
            {
                var line = new System.Windows.Shapes.Line
                {
                    X2 = 23, Y1 = 2, Y2 = 2, Stroke = color, StrokeThickness = 2.5,
                    VerticalAlignment = VerticalAlignment.Center
                };
                if (dashed) line.StrokeDashArray = new DoubleCollection { 2, 1 };
                var text = Text(label, 12, "Ink", true);
                text.Foreground = color;
                return Row(line, text);
            }
            var legend = Row(Key("CPU (%)", CpuColor, false), Key("RAM (GiB)", RamColor, true));
            legend.Children[1].SetValue(MarginProperty, new Thickness(18, 0, 0, 0));
            legend.VerticalAlignment = VerticalAlignment.Center;
            return legend;
        }

        internal bool Update(Sample[] values, bool running)
        {
            if (ReferenceEquals(samples, values) && active == running) return false;
            samples = values;
            active = running;
            InvalidateVisual();
            return true;
        }

        protected override void OnRender(DrawingContext dc)
        {
            var width = ActualWidth - Side * 2;
            const double top = 13;
            var height = ActualHeight - top - 34;
            if (width <= 0 || height <= 0) return;
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            void Label(string value, Brush color, double x, double y, double align)
            {
                var text = new FormattedText(value, AppCulture, FlowDirection.LeftToRight, Font, 11.5, color, dpi);
                dc.DrawText(text, new Point(x - text.Width * align, y - text.Height / 2));
            }

            // Scale each axis independently. A process working set can exceed the heap cap.
            var peakCpu = samples.Length == 0 ? 100 : samples.Max(s => s.Cpu);
            double cpuMax = peakCpu switch { <= 4 => 4, <= 12 => 12, <= 24 => 24, <= 50 => 50, _ => 100 };
            var peakRam = samples.Length == 0 ? 1 : samples.Max(s => s.Memory) / GiB;
            var ramMax = Math.Max(1, Math.Ceiling(peakRam));
            var grid = new Pen(Brush("Line"), 1);
            var muted = Brush("Muted");
            var count = width < 440 ? 3 : 4;
            var last = samples.Length == 0 ? DateTime.Now : samples[^1].Time;
            var seconds = samples.Length == 0 ? 600 : Math.Clamp((last - samples[0].Time).TotalSeconds, 12, 600);
            var start = last.AddSeconds(-seconds);
            for (var i = 0; i <= 4; i++)
            {
                var fraction = i / 4d;
                var y = top + height * (1 - fraction);
                dc.DrawLine(grid, new Point(Side, y), new Point(Side + width, y));
                Label((cpuMax * fraction).ToString("0.#", AppCulture) + "%", CpuColor, Side - 9, y, 1);
                Label((ramMax * fraction).ToString("0.##", AppCulture), RamColor, Side + width + 9, y, 0);
            }
            for (var i = 0; i <= count; i++)
            {
                var t = i / (double)count;
                var x = Side + width * t;
                dc.DrawLine(grid, new Point(x, top), new Point(x, top + height));
                if (samples.Length > 0)
                    Label(start.AddSeconds(seconds * t).ToString("HH:mm:ss", AppCulture), muted, x, top + height + 16, .5);
            }
            if (samples.Length == 0)
            {
                Label(active ? T("Collecting samples…", "Raccolta dati…") : T("Start the server to see live data", "Avvia il server per vedere i dati"),
                    Brush("Ink"), Side + width / 2, top + height / 2, .5);
                return;
            }

            void Plot(bool cpu)
            {
                var color = cpu ? CpuColor : RamColor;
                var pen = new Pen(color, 2.2) { LineJoin = PenLineJoin.Round };
                if (!cpu) pen.DashStyle = new DashStyle(new double[] { 3, 1.6 }, 0);
                var path = new StreamGeometry();
                Point point = default;
                using (var figure = path.Open())
                {
                    for (int i = 0; i < samples.Length; i++)
                    {
                        var s = samples[i];
                        var value = cpu ? s.Cpu / cpuMax : s.Memory / GiB / ramMax;
                        var elapsed = (s.Time - start).TotalSeconds;
                        point = new Point(Side + width * Math.Clamp(elapsed / seconds, 0, 1),
                            top + height * (1 - Math.Clamp(value, 0, 1)));
                        if (i == 0) figure.BeginFigure(point, false, false);
                        else figure.LineTo(point, true, false);
                    }
                }
                path.Freeze();
                dc.DrawGeometry(null, pen, path);
                dc.DrawEllipse(color, new Pen(Brush("SolidSurface"), 1.2), point, 4, 4);
            }
            Plot(true);
            Plot(false);
        }
    }
}

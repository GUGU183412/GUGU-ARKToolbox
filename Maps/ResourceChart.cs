using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GuguToolbox.Controls
{
    public sealed class ResourceChart : FrameworkElement
    {
        private class Pin
        {
            public Point Point;
            public List<ResourceArea> Items = new List<ResourceArea>();
        }

        private readonly List<Pin> pins = new List<Pin>();
        private readonly Dictionary<string, Brush> colors = new Dictionary<string, Brush>();
        private BitmapSource chart;
        private List<ResourceArea> areas = new List<ResourceArea>();
        private Point start, center = new Point(50, 50), original;
        private double zoom = 1;
        private bool moving;
        private ResourceArea selected;
        private double Scale => Math.Max(1, Math.Min(ActualWidth, ActualHeight) - 36) * zoom / 100;
        private Rect View
        {
            get
            {
                double width = Math.Min(Scale * 100, Math.Max(1, ActualWidth - 36));
                double height = Math.Min(Scale * 100, Math.Max(1, ActualHeight - 36));
                return new Rect(Middle.X-width/2, Middle.Y-height/2, width, height);
            }
        }
        private Point Middle => new Point(ActualWidth / 2, ActualHeight / 2);
        private Point Project(double lon, double lat) => Middle + (new Point(lon,lat) - center) * Scale;
        private Point Gps(Point p) => center + (p - Middle) / Scale;
        internal event Action<ResourceArea> Selected;
        internal event Action<string> Status;
        internal ResourceArea Current => selected;
        internal double Zoom => zoom;

        public ResourceChart()
        {
            ClipToBounds = true;
            Focusable = true;
            Cursor = Cursors.Hand;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        }

        internal void SetChart(BitmapSource source)
        {
            chart = source;
            areas.Clear();
            colors.Clear();
            Pick(null);
            Reset();
        }

        internal void Filter(IEnumerable<ResourceArea> values)
        {
            areas = values.ToList();
            if (!areas.Contains(selected)) Pick(null);
            InvalidateVisual();
        }

        internal void Reset()
        {
            Pick(null);
            center = new Point(50,50);
            zoom = 1;
            Update();
        }

        private void Update()
        {
            double rx = View.Width/(Scale*2), ry = View.Height/(Scale*2);
            center.X = Math.Max(rx, Math.Min(100-rx, center.X));
            center.Y = Math.Max(ry, Math.Min(100-ry, center.Y));
            Status?.Invoke(null);
            InvalidateVisual();
        }

        internal void Magnify(double factor, Point? anchor = null)
        {
            Point pixel = anchor ?? Middle;
            Point before = Gps(pixel);
            zoom = Math.Max(1, Math.Min(32, zoom*factor));
            center += before - Gps(pixel);
            Update();
        }

        private void Pick(ResourceArea area)
        {
            selected = area;
            Selected?.Invoke(area);
            InvalidateVisual();
        }

        private Brush ColorFor(string color)
        {
            Brush result;
            if (!colors.TryGetValue(color, out result))
            {
                result = (Brush)new BrushConverter().ConvertFromString(color);
                result.Freeze();
                colors.Add(color, result);
            }
            return result;
        }

        private void Label(DrawingContext dc, string text, Point p, Brush ink, double size = 10)
        {
            var run = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI Semibold"), size, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(run, new Point(p.X - run.Width/2, p.Y - run.Height/2));
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            pins.Clear();
            if (chart == null || ActualHeight < 38 || ActualWidth < 38) return;
            var view = View;
            var ink = (Brush)FindResource("ArkTextSecondaryBrush");
            dc.PushClip(new RectangleGeometry(view, 6, 6));
            dc.DrawImage(chart, new Rect(Project(0,0),Project(100,100)));
            var grid = new Pen(ColorFor("#4025444A"), .8);
            int step = zoom >= 12 ? 1 : zoom >= 5 ? 2 : zoom >= 2 ? 5 : 10;
            for (int i = 0; i <= 100; i+=step)
            {
                dc.DrawLine(grid, Project(i,0), Project(i,100));
                dc.DrawLine(grid, Project(0,i), Project(100,i));
            }
            dc.Pop();
            for (int i = 0; i <= 100; i+=step)
            {
                Point p = Project(i,i);
                if (p.X>=view.Left-.1 && p.X<=view.Right+.1)
                    Label(dc,i.ToString(),new Point(p.X,view.Top-8),ink);
                if (p.Y>=view.Top-.1 && p.Y<=view.Bottom+.1)
                    Label(dc,i.ToString(),new Point(view.Left-10,p.Y),ink);
            }
            foreach (var area in areas)
            {
                Point p = Project(area.Lon,area.Lat);
                if (!view.Contains(p)) continue;
                var group = pins.FirstOrDefault(g => (g.Point-p).Length < 22);
                if (group == null) pins.Add(group = new Pin { Point=p });
                group.Items.Add(area);
            }
            var edge = new Pen(Brushes.White,1.6);
            foreach (var pin in pins)
            {
                Point p = pin.Point;
                bool cluster = pin.Items.Count>1;
                double r = cluster ? 10 : 7;
                if (pin.Items.Contains(selected))
                    dc.DrawEllipse(null,new Pen(ColorFor("#103E3A"),2),p,r+3,r+3);
                dc.DrawEllipse(ColorFor("#55203946"),null,p+new Vector(0,1),r+1,r+1);
                dc.DrawEllipse(cluster ? ColorFor("#153C47") : ColorFor(pin.Items[0].Color),edge,p,r,r);
                if (cluster) Label(dc,pin.Items.Count.ToString(),p,Brushes.White,11);
                else dc.DrawEllipse(Brushes.White,null,p,1.8,1.8);
            }
        }

        private Pin Hit(Point p) => pins.OrderBy(pin => (pin.Point-p).LengthSquared)
            .FirstOrDefault(pin => (pin.Point-p).Length<=11);

        private void Inspect(Point pixel)
        {
            var hit = Hit(pixel);
            if (hit != null)
            {
                Status?.Invoke(hit.Items.Count>1 ? hit.Items.Count+" 个采集区 · 点击放大" :
                    hit.Items[0].Name+"  "+hit.Items[0].Coordinates);
                return;
            }
            Point p = Gps(pixel);
            Status?.Invoke(View.Contains(pixel)
                ? string.Format(CultureInfo.InvariantCulture,"纬度 {0:F1}   经度 {1:F1}",p.Y,p.X) : null);
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            Magnify(e.Delta > 0 ? 1.4 : 1/1.4, e.GetPosition(this));
            e.Handled = true;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Focus();
            start = e.GetPosition(this);
            original = center;
            moving = false;
            CaptureMouse();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Point p = e.GetPosition(this);
            if (IsMouseCaptured && (moving || (p-start).Length > 3))
            {
                moving = true;
                center = original - (p-start)/Scale;
                Update();
            }
            Inspect(p);
        }

        protected override void OnMouseLeave(MouseEventArgs e) { Status?.Invoke(null); }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (!IsMouseCaptured) return;
            ReleaseMouseCapture();
            if (moving) return;
            Activate(e.GetPosition(this));
        }

        internal void Activate(Point pixel)
        {
            var pin = Hit(pixel);
            if (pin == null || pin.Items.Count==1) Pick(pin?.Items[0]);
            else
            {
                Pick(null);
                center = new Point(pin.Items.Average(a=>a.Lon), pin.Items.Average(a=>a.Lat));
                // Separate close pairs in one click, while keeping larger groups in view.
                double factor = pin.Items.Count == 2
                    ? Math.Max(2, 42 / Math.Max(.01, (Project(pin.Items[1].Lon,pin.Items[1].Lat)-pin.Point).Length))
                    : 3;
                zoom = Math.Min(32, zoom*factor);
                Update();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            switch(e.Key)
            {
                case Key.OemPlus:
                case Key.Add: Magnify(1.6); break;
                case Key.OemMinus:
                case Key.Subtract: Magnify(1/1.6); break;
                case Key.Left: center.X-=8/zoom; break;
                case Key.Right: center.X+=8/zoom; break;
                case Key.Up: center.Y-=8/zoom; break;
                case Key.Down: center.Y+=8/zoom; break;
                case Key.Home: Reset(); break;
                case Key.Tab: base.OnKeyDown(e); return;
                case Key.Enter:
                    if (areas.Count==0) return;
                    Pick(areas[(areas.IndexOf(selected)+1)%areas.Count]);
                    center = new Point(selected.Lon,selected.Lat);
                    break;
                default: base.OnKeyDown(e); return;
            }
            Update();
            e.Handled = true;
        }
    }
}

using System;
using System.Windows;
using System.Windows.Media;

namespace ACLISessionManager.Wpf
{
    public sealed class DeviceTreeIcon : FrameworkElement
    {
        public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
            nameof(Kind), typeof(string), typeof(DeviceTreeIcon),
            new FrameworkPropertyMetadata("Laptop", FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
            nameof(Accent), typeof(Brush), typeof(DeviceTreeIcon),
            new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));

        public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
        public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            var w = Math.Max(1, ActualWidth);
            var h = Math.Max(1, ActualHeight);
            var sx = w / 20.0;
            var sy = h / 20.0;
            dc.PushTransform(new ScaleTransform(sx, sy));
            var pen = new Pen(Accent, 1.55) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };

            switch (Kind)
            {
                case "Folder": DrawFolder(dc, pen, null); break;
                case "FavoriteFolder": DrawFavoriteFolder(dc, pen); break;
                case "XiqFolder": DrawFolder(dc, new Pen(new SolidColorBrush(Color.FromRgb(75,145,247)),1.55){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round}, "Xiq"); break;
                case "FabricFolder": DrawFolder(dc, new Pen(new SolidColorBrush(Color.FromRgb(52,194,132)),1.55){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round}, "Fabric"); break;
                case "Switch": DrawSwitch(dc, pen); break;
                case "Endpoint": DrawEndpoint(dc, pen); break;
                case "AccessPoint": DrawAccessPoint(dc, pen); break;
                case "Phone": DrawPhone(dc, pen); break;
                case "Firewall": DrawFirewall(dc, pen); break;
                case "Server": DrawServer(dc, pen); break;
                case "Internet": DrawInternet(dc, pen); break;
                case "EyeOpen": DrawEye(dc, pen, false); break;
                case "EyeClosed": DrawEye(dc, pen, true); break;
                default: DrawLaptop(dc, pen); break;
            }
            dc.Pop();
        }

        private static void DrawFolder(DrawingContext dc,Pen pen,string syncKind)
        {
            var figure=new PathFigure{StartPoint=new Point(2.2,6.1),IsClosed=true};
            figure.Segments.Add(new LineSegment(new Point(8,6.1),true));figure.Segments.Add(new LineSegment(new Point(10,8),true));figure.Segments.Add(new LineSegment(new Point(17.8,8),true));figure.Segments.Add(new LineSegment(new Point(17.8,16.8),true));figure.Segments.Add(new LineSegment(new Point(2.2,16.8),true));
            dc.DrawGeometry(null,pen,new PathGeometry(new[]{figure}));
            if(syncKind==null)return;
            var badgeBrush=pen.Brush;dc.DrawEllipse(badgeBrush,null,new Point(15.2,14.8),4.1,4.1);var whitePen=new Pen(Brushes.White,1.15){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
            if(syncKind=="Xiq")
            {
                dc.DrawArc(whitePen,new Point(12.9,14.1),new Point(15.8,12.7),new Size(2.4,2.4));dc.DrawLine(whitePen,new Point(15.8,12.7),new Point(15.1,12.4));dc.DrawArc(whitePen,new Point(17.4,15.5),new Point(14.5,16.9),new Size(2.4,2.4));dc.DrawLine(whitePen,new Point(14.5,16.9),new Point(15.2,17.2));
            }
            else
            {
                dc.DrawEllipse(Brushes.White,null,new Point(13.2,13.5),.7,.7);dc.DrawEllipse(Brushes.White,null,new Point(17.1,13.5),.7,.7);dc.DrawEllipse(Brushes.White,null,new Point(15.2,16.7),.7,.7);dc.DrawLine(whitePen,new Point(13.8,13.8),new Point(14.8,16.1));dc.DrawLine(whitePen,new Point(16.6,13.8),new Point(15.6,16.1));dc.DrawLine(whitePen,new Point(13.9,13.5),new Point(16.4,13.5));
            }
        }

        private static void DrawFavoriteFolder(DrawingContext dc, Pen pen)
        {
            DrawFolder(dc, pen, null);
            var points = new[] { new Point(14.8,10.2), new Point(16,12.5), new Point(18.6,12.9), new Point(16.7,14.7), new Point(17.2,17.3), new Point(14.8,16.1), new Point(12.4,17.3), new Point(12.9,14.7), new Point(11,12.9), new Point(13.6,12.5) };
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(points[0], true, true);
                for (var i = 1; i < points.Length; i++) context.LineTo(points[i], true, false);
            }
            dc.DrawGeometry(pen.Brush, null, geometry);
        }

        private void DrawLaptop(DrawingContext dc, Pen pen)
        {
            dc.DrawRoundedRectangle(null, pen, new Rect(3, 3.5, 14, 10), 1, 1);
            dc.DrawLine(pen, new Point(1.8, 16.4), new Point(18.2, 16.4));
            dc.DrawLine(pen, new Point(5.2, 13.7), new Point(4.1, 16.1));
            dc.DrawLine(pen, new Point(14.8, 13.7), new Point(15.9, 16.1));
        }

        private void DrawEndpoint(DrawingContext dc, Pen pen)
        {
            // Neutral workstation / thin-client symbol. Unlike the laptop icon,
            // this does not assume a particular form factor for an LLDP station.
            dc.DrawRoundedRectangle(null, pen, new Rect(1.6, 3.1, 12.1, 9.5), 1.2, 1.2);
            dc.DrawLine(pen, new Point(7.65, 12.8), new Point(7.65, 15.8));
            dc.DrawLine(pen, new Point(4.8, 16.7), new Point(10.5, 16.7));
            dc.DrawRoundedRectangle(null, pen, new Rect(15.1, 5.2, 3.5, 11.4), .8, .8);
            dc.DrawLine(pen, new Point(16.1, 8), new Point(17.6, 8));
            dc.DrawLine(pen, new Point(16.1, 10.2), new Point(17.6, 10.2));
            dc.DrawEllipse(Accent, null, new Point(16.85, 14.2), .55, .55);
        }

        private void DrawSwitch(DrawingContext dc, Pen pen)
        {
            dc.DrawRoundedRectangle(null, pen, new Rect(1.8, 5.2, 16.4, 9.6), 1.8, 1.8);
            dc.DrawLine(pen, new Point(3, 7.8), new Point(17, 7.8));
            for (var i = 0; i < 5; i++)
                dc.DrawRoundedRectangle(Accent, null, new Rect(3.1 + i * 2.45, 10, 1.35, 1.7), .3, .3);
            dc.DrawEllipse(Accent, null, new Point(16, 10.85), .85, .85);
            dc.DrawLine(pen, new Point(5, 3.2), new Point(15, 3.2));
        }

        private void DrawAccessPoint(DrawingContext dc, Pen pen)
        {
            // Technical radio access point: compact appliance body, two
            // external antennas and an unmistakable wireless signal mark.
            dc.DrawLine(pen, new Point(6.2, 6.2), new Point(2.7, 1.4));
            dc.DrawLine(pen, new Point(13.8, 6.2), new Point(17.3, 1.4));
            dc.DrawRoundedRectangle(null, pen, new Rect(3.6, 5.8, 12.8, 11.4), 2.2, 2.2);
            dc.DrawArc(pen, new Point(6.4, 10.8), new Point(13.6, 10.8), new Size(4.6, 4.6));
            dc.DrawArc(pen, new Point(7.9, 12.8), new Point(12.1, 12.8), new Size(2.8, 2.8));
            dc.DrawEllipse(Accent, null, new Point(10, 14.6), 1.05, 1.05);
        }

        private void DrawFirewall(DrawingContext dc, Pen pen)
        {
            // Compact security-appliance front plate: shield bay on the left,
            // packet-filter bars in the centre and physical ports on the right.
            dc.DrawRoundedRectangle(null, pen, new Rect(1.2, 4, 17.6, 12), 2, 2);
            var shield = new StreamGeometry();
            using (var ctx = shield.Open())
            {
                ctx.BeginFigure(new Point(3.2, 6.1), true, true);
                ctx.LineTo(new Point(6.4, 6.1), true, false);
                ctx.LineTo(new Point(6.1, 10.8), true, false);
                ctx.LineTo(new Point(4.8, 13.1), true, false);
                ctx.LineTo(new Point(3.5, 10.8), true, false);
            }
            dc.DrawGeometry(Accent, null, shield);
            dc.DrawLine(new Pen(Brushes.White, .8), new Point(4, 9.1), new Point(4.6, 9.8));
            dc.DrawLine(new Pen(Brushes.White, .8), new Point(4.6, 9.8), new Point(5.7, 8.1));
            for (var row = 0; row < 3; row++)
            {
                var y = 6.5 + row * 3.1;
                dc.DrawLine(pen, new Point(8, y), new Point(12.2, y));
                dc.DrawLine(pen, new Point(8.8, y + 1.1), new Point(11.4, y + 1.1));
            }
            dc.DrawRoundedRectangle(null, pen, new Rect(14.2, 6.3, 2.4, 2.2), .35, .35);
            dc.DrawRoundedRectangle(null, pen, new Rect(14.2, 11.5, 2.4, 2.2), .35, .35);
        }

        private void DrawPhone(DrawingContext dc, Pen pen)
        {
            dc.DrawRoundedRectangle(null, pen, new Rect(5.2, 2.2, 9.6, 15.6), 1.8, 1.8);
            dc.DrawLine(pen, new Point(7.2, 5.2), new Point(12.8, 5.2));
            dc.DrawLine(pen, new Point(7.2, 13.9), new Point(12.8, 13.9));
            dc.DrawEllipse(Accent, null, new Point(10, 16), .7, .7);
            dc.DrawArc(pen, new Point(3.1, 5.8), new Point(3.1, 12.5), new Size(3.4, 3.4));
        }

        private void DrawInternet(DrawingContext dc, Pen pen)
        {
            dc.DrawEllipse(null, pen, new Point(10, 10), 7.6, 7.6);
            dc.DrawEllipse(null, pen, new Point(10, 10), 3.5, 7.6);
            dc.DrawLine(pen, new Point(2.8, 7.2), new Point(17.2, 7.2));
            dc.DrawLine(pen, new Point(2.8, 12.8), new Point(17.2, 12.8));
        }

        private void DrawServer(DrawingContext dc, Pen pen)
        {
            dc.DrawRoundedRectangle(null, pen, new Rect(3, 1.8, 14, 16.4), 1.4, 1.4);
            dc.DrawLine(pen, new Point(3.4, 7.2), new Point(16.6, 7.2));
            dc.DrawLine(pen, new Point(3.4, 12.7), new Point(16.6, 12.7));
            for (var row = 0; row < 3; row++)
            {
                dc.DrawEllipse(Accent, null, new Point(6, 4.5 + row * 5.5), .8, .8);
                dc.DrawLine(pen, new Point(9, 4.5 + row * 5.5), new Point(14, 4.5 + row * 5.5));
            }
        }

        private void DrawEye(DrawingContext dc, Pen pen, bool closed)
        {
            var upper = new PathFigure { StartPoint = new Point(1.5, 10), IsClosed = false };
            upper.Segments.Add(new BezierSegment(new Point(5.2, 4.2), new Point(14.8, 4.2), new Point(18.5, 10), true));
            var lower = new PathFigure { StartPoint = new Point(18.5, 10), IsClosed = false };
            lower.Segments.Add(new BezierSegment(new Point(14.8, 15.8), new Point(5.2, 15.8), new Point(1.5, 10), true));
            dc.DrawGeometry(null, pen, new PathGeometry(new[] { upper, lower }));
            if (!closed) dc.DrawEllipse(null, pen, new Point(10, 10), 2.5, 2.5);
            else dc.DrawLine(new Pen(Accent, 2.0) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, new Point(3, 3), new Point(17, 17));
        }
    }

    internal static class DrawingContextExtensions
    {
        internal static void DrawArc(this DrawingContext dc, Pen pen, Point start, Point end, Size radius)
        {
            var figure = new PathFigure { StartPoint = start, IsClosed = false };
            figure.Segments.Add(new ArcSegment(end, radius, 0, false, SweepDirection.Counterclockwise, true));
            dc.DrawGeometry(null, pen, new PathGeometry(new[] { figure }));
        }
    }
}

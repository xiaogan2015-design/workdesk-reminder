using System;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Drawing = System.Drawing;

namespace WorkDesk
{
    internal static class AppearanceIcons
    {
        private static readonly string[] Original = { "\uE80F", "\uE8A5", "\uE70F", "\uE70B", "\uE7B8", "\uE713" };
        private static readonly string[] Navigation = {
            "M 2,9 L 10,2 18,9 M 4,8 L 4,18 8,18 8,12 12,12 12,18 16,18 16,8",
            "M 2,4 L 18,4 18,18 2,18 Z M 2,8 L 18,8 M 7,2 L 7,6 M 13,2 L 13,6 M 6,12 L 10,12 M 6,15 L 14,15",
            "M 3,2 L 17,2 17,13 12,18 3,18 Z M 12,18 L 12,13 17,13 M 6,6 L 14,6 M 6,10 L 14,10",
            "M 4,2 L 12,2 16,6 16,18 4,18 Z M 12,2 L 12,6 16,6 M 7,10 L 13,10 M 7,14 L 13,14",
            "M 2,3 L 18,3 18,7 2,7 Z M 4,7 L 4,18 16,18 16,7 M 8,11 L 12,11",
            "M 8,2 L 12,2 13,5 16,5 18,8 16,10 18,12 16,15 13,15 12,18 8,18 7,15 4,15 2,12 4,10 2,8 4,5 7,5 Z M 10,7 A 3,3 0 1 1 10,13 A 3,3 0 1 1 10,7"
        };

        internal static FrameworkElement NavigationGlyph(int index, WorkspaceStyle style)
        {
            if (style == WorkspaceStyle.Original)
                return new TextBlock { Text = Original[index], FontFamily = new FontFamily("Segoe MDL2 Assets"), VerticalAlignment = VerticalAlignment.Center };

            var glyph = new Path {
                Data = Geometry.Parse(Navigation[index]), Stretch = Stretch.Uniform,
                Width = style == WorkspaceStyle.Lines ? 21 : 17, Height = style == WorkspaceStyle.Lines ? 21 : 17,
                StrokeThickness = style == WorkspaceStyle.Cards || style == WorkspaceStyle.Lines ? 2 : 1.6,
                StrokeLineJoin = style == WorkspaceStyle.Compact ? PenLineJoin.Miter : PenLineJoin.Round,
                VerticalAlignment = VerticalAlignment.Center
            };
            glyph.SetResourceReference(Shape.StrokeProperty, "AccentInk");
            if (style == WorkspaceStyle.Cards || style == WorkspaceStyle.TopNav)
                glyph.SetResourceReference(Shape.FillProperty, "AccentSoft");
            return glyph;
        }

        internal static Drawing.Icon Create(AppearanceSettings settings, int size)
        {
            if (settings.Layout == WorkspaceStyle.Original && settings.Palette == ThemeColor.ClassicPurple)
            {
                var original = Drawing.Icon.ExtractAssociatedIcon(StartupRegistration.Executable);
                if (original != null) return original;
            }

            bool strong = settings.Layout == WorkspaceStyle.Original || settings.Layout == WorkspaceStyle.Cards || settings.Layout == WorkspaceStyle.Lines;
            var background = IconColor(strong ? "Accent" : "AccentSoft");
            var ink = strong ? Drawing.Color.White : IconColor("AccentInk");
            using (var bitmap = new Drawing.Bitmap(size, size))
            using (var drawing = Drawing.Graphics.FromImage(bitmap))
            using (var tile = new GraphicsPath())
            using (var fill = new Drawing.SolidBrush(background))
            using (var pen = new Drawing.Pen(ink, settings.Layout == WorkspaceStyle.Lines ? 2.5f :
                settings.Layout == WorkspaceStyle.Cards ? 4f : 3.5f))
            {
                drawing.SmoothingMode = SmoothingMode.AntiAlias;
                drawing.ScaleTransform(size / 48f, size / 48f);
                if (settings.Layout == WorkspaceStyle.TopNav) tile.AddEllipse(2, 2, 44, 44);
                else
                {
                    int diameter = settings.Layout == WorkspaceStyle.Compact ? 10 : settings.Layout == WorkspaceStyle.Original ? 14 : 18;
                    tile.AddArc(2, 2, diameter, diameter, 180, 90);
                    tile.AddArc(46 - diameter, 2, diameter, diameter, 270, 90);
                    tile.AddArc(46 - diameter, 46 - diameter, diameter, diameter, 0, 90);
                    tile.AddArc(2, 46 - diameter, diameter, diameter, 90, 90);
                    tile.CloseFigure();
                }
                drawing.FillPath(fill, tile);
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                drawing.DrawArc(pen, 11, 11, 26, 26, 17, 304);
                drawing.DrawLines(pen, new[] { new Drawing.Point(17, 24), new Drawing.Point(23, 30), new Drawing.Point(35, 18) });
                var handle = bitmap.GetHicon();
                try { return (Drawing.Icon)Drawing.Icon.FromHandle(handle).Clone(); }
                finally { DestroyIcon(handle); }
            }
        }

        private static Drawing.Color IconColor(string key)
        {
            var color = AppearancePalette.Brush(key).Color;
            return Drawing.Color.FromArgb(color.R, color.G, color.B);
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr icon);
    }
}

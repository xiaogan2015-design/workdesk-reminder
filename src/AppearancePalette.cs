using System.Windows;
using System.Windows.Media;

namespace WorkDesk
{
    internal static class AppearancePalette
    {
        private sealed class Palette
        {
            public readonly Color Canvas, Accent, Soft, DarkRail, LightRail, HeroStart, HeroEnd;

            public Palette(string canvas, string accent, string soft, string darkRail, string lightRail, string heroStart, string heroEnd)
            {
                Canvas = ColorOf(canvas);
                Accent = ColorOf(accent);
                Soft = ColorOf(soft);
                DarkRail = ColorOf(darkRail);
                LightRail = ColorOf(lightRail);
                HeroStart = ColorOf(heroStart);
                HeroEnd = ColorOf(heroEnd);
            }
        }

        internal static readonly string[] Names = { "经典紫", "深蓝", "青绿", "柔雾蓝灰", "暖米白", "雾蓝", "中性雾灰" };
        private static readonly Palette[] Palettes = {
            new Palette("#F5F5FB", "#6040CB", "#EDE8FD", "#241B3D", "#F1ECFA", "#39236F", "#6041BD"),
            new Palette("#F3F7FC", "#2657BB", "#E7F0FC", "#152840", "#EAF1FB", "#1E4375", "#2B65A8"),
            new Palette("#F3F8F6", "#0B746F", "#E1F5F0", "#112F32", "#E8F4F0", "#175150", "#237D79"),
            new Palette("#F4F9FB", "#34586C", "#DFEDF4", "#243D4B", "#E7F2F6", "#294653", "#3E6377"),
            new Palette("#FAF8F5", "#986047", "#F1E4D7", "#49372D", "#F2EDE4", "#614633", "#895B43"),
            new Palette("#FAFCFE", "#2E66A2", "#E5F1FC", "#1C334D", "#EAF4FC", "#234D79", "#376EA6"),
            new Palette("#F2F3F4", "#454B4F", "#E2E5E7", "#282D30", "#E9ECEE", "#363C40", "#565D61")
        };

        internal static void Apply(ResourceDictionary resources, ThemeColor choice, WorkspaceStyle layout)
        {
            var palette = Palettes[(int)choice];
            bool purple = choice == ThemeColor.ClassicPurple;
            bool neutral = choice == ThemeColor.NeutralGray;
            bool original = layout == WorkspaceStyle.Original;
            var ink = ColorOf(purple ? "#211A37" : choice == ThemeColor.WarmIvory ? "#30241E" :
                choice == ThemeColor.SkyBlue ? "#18283E" : neutral ? "#222629" : "#24323D");
            var surface = neutral ? ColorOf("#FCFCFC") : Colors.White;
            var line = purple ? ColorOf("#E8E4F1") : Mix(Colors.White, palette.Accent, 0.20);
            var active = original
                ? (purple ? ColorOf("#493780") : Mix(palette.DarkRail, palette.Accent, 0.57))
                : Mix(palette.LightRail, palette.Accent, 0.15);
            if (original && neutral) active = Mix(palette.DarkRail, Colors.White, .17);
            Put(resources, "Canvas", palette.Canvas);
            Put(resources, "PageCanvas", neutral ? Colors.White : palette.Canvas);
            Put(resources, "Surface", surface);
            Put(resources, "Ink", ink);
            Put(resources, "Muted", purple ? ColorOf("#635C75") : Mix(ink, Colors.White, .24));
            Put(resources, "Line", line);
            Put(resources, "Accent", palette.Accent);
            Put(resources, "AccentSoft", palette.Soft);
            Put(resources, "PanelTint", Mix(surface, palette.Soft, neutral ? .83 : .66));
            Put(resources, "AccentInk", purple ? ColorOf("#492A9E") : Mix(palette.Accent, ink, .26));
            Put(resources, "FieldSurface", purple ? ColorOf("#FCFBFF") : Mix(Colors.White, palette.Soft, .25));
            Put(resources, "FieldLine", purple ? ColorOf("#DDD6EC") : Mix(Colors.White, palette.Accent, .30));
            Put(resources, "FocusLine", purple ? ColorOf("#896CDD") : palette.Accent);
            Put(resources, "NeutralMark", purple ? ColorOf("#AA9BBF") : Mix(Colors.White, ink, .53));
            Put(resources, "ToggleTrack", purple ? ColorOf("#D9D2E9") : Mix(Colors.White, ink, .18));
            Put(resources, "NavSelection", active);
            Put(resources, "NavInk", original ? (purple ? ColorOf("#E7DEF7") : palette.Soft) : ink);
            Put(resources, "NavStrong", original ? Colors.White : ink);
            Put(resources, "NavBadge", original ? Mix(palette.DarkRail, palette.Accent, .18) : Mix(palette.LightRail, palette.Accent, .08));
            Put(resources, "HeaderInk", original ? Colors.White : ink);
            Put(resources, "HeaderHint", original ? palette.Soft : Mix(ink, Colors.White, .24));
            Put(resources, "HeaderButtonInk", purple ? ColorOf("#3E257D") : palette.Accent);
            resources["NavSurface"] = !original && choice == ThemeColor.SoftMist && layout != WorkspaceStyle.TopNav
                ? Gradient(palette.LightRail, ColorOf("#EDF6F5"), new Point(0, 1))
                : (Brush)Paint(original ? palette.DarkRail : palette.LightRail);
            resources["HeaderSurface"] = original
                ? Gradient(palette.HeroStart, palette.HeroEnd, new Point(1, .9))
                : (Brush)Paint(palette.Soft);
            resources["MetricsSurface"] = neutral ? (Brush)Paint(palette.Soft)
                : Gradient(Mix(Colors.White, palette.Soft, .78), palette.Soft, new Point(1, .45));
        }

        internal static SolidColorBrush Brush(string key)
        {
            return (SolidColorBrush)Application.Current.FindResource(key);
        }

        private static Color ColorOf(string value) { return (Color)ColorConverter.ConvertFromString(value); }

        private static Color Mix(Color first, Color second, double amount)
        {
            return Color.FromRgb((byte)(first.R + (second.R - first.R) * amount),
                (byte)(first.G + (second.G - first.G) * amount), (byte)(first.B + (second.B - first.B) * amount));
        }

        private static SolidColorBrush Paint(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static Brush Gradient(Color first, Color second, Point end)
        {
            var brush = new LinearGradientBrush(first, second, new Point(0, 0), end);
            brush.Freeze();
            return brush;
        }

        private static void Put(ResourceDictionary resources, string key, Color color) { resources[key] = Paint(color); }
    }
}

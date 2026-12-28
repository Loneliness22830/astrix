using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Lumen
{
    static class Theme
    {
        //                                       темна      світла     приватна
        static readonly string[,] Table =
        {
            { "Bg",        "#0A1024", "#DBE4F8", "#130B28" },
            { "Surface",   "#0E1632", "#FFFFFF", "#1A1035" },
            { "Field",     "#18234D", "#F3F6FE", "#2A1C50" },
            { "Card",      "#131C42", "#FFFFFF", "#221642" },
            { "Tile",      "#141E44", "#EAF0FD", "#231743" },
            { "Selected",  "#1F2D63", "#FFFFFF", "#38266A" },
            { "Hover",     "#1A2653", "#C9D7F6", "#2D1F56" },
            { "Line",      "#2A3A77", "#C3D1F1", "#432F78" },
            { "Text",      "#EDF2FF", "#14204A", "#F3EDFF" },
            { "Muted",     "#A9B7E6", "#4E5F8C", "#B8A8DE" },
            { "Accent",    "#7FB2FF", "#2A62EE", "#B490FF" },
            { "OnAccent",  "#081030", "#FFFFFF", "#170B33" },
            { "Danger",    "#FF8C9B", "#C1273F", "#FF8C9B" },
            { "SkyTop",    "#080D20", "#C4D6FB", "#0D0720" },
            { "SkyLow",    "#132458", "#EFF4FF", "#2A1560" },
            { "SkyGlow",   "#5F9DFF", "#5C93FF", "#A777FF" },
            { "SkyDisc",   "#0A1024", "#FBFCFF", "#130B28" },
        };

        public static bool SystemDark()
        {
            try { return Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0), 0); }
            catch (Exception) { return true; }
        }
        public static bool Dark => Store.Settings.Theme == "dark" || Store.Settings.Theme == "auto" && SystemDark();

        public static ResourceDictionary Make(bool isPrivate)
        {
            int col = isPrivate ? 3 : Dark ? 1 : 2;
            var d = new ResourceDictionary();
            for (int i = 0; i < Table.GetLength(0); i++)
            {
                var c = (Color)ColorConverter.ConvertFromString(Table[i, col]);
                var b = new SolidColorBrush(c); b.Freeze();
                d[Table[i, 0]] = b; d[Table[i, 0] + "Color"] = c;
            }
            return d;
        }

        public static Color Get(FrameworkElement e, string key) => (Color)e.FindResource(key + "Color");
        public static int Ref(Color c) => c.R | c.G << 8 | c.B << 16;
    }
}

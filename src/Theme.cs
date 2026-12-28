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
            { "Bg",        "#0A1130", "#D9E3FA", "#150D2B" },
            { "Surface",   "#17224F", "#F6F8FF", "#2B1C50" },
            { "Field",     "#0F1A40", "#E6EDFC", "#1D1239" },
            { "Card",      "#131D47", "#FFFFFF", "#23173F" },
            { "Hover",     "#22306A", "#CEDBF8", "#3A2769" },
            { "Line",      "#26356F", "#BDCDF1", "#402D70" },
            { "Text",      "#EAF0FF", "#142048", "#F1EBFF" },
            { "Muted",     "#9BA9D6", "#53648F", "#AE9FD2" },
            { "Accent",    "#5C8DFF", "#2A62EE", "#A77BFF" },
            { "OnAccent",  "#071033", "#FFFFFF", "#170B33" },
            { "Danger",    "#FF7C8E", "#C62A44", "#FF7C8E" },
            { "SkyTop",    "#070C26", "#9FBDF7", "#0D0720" },
            { "SkyLow",    "#2347B4", "#F3F7FF", "#4A2A92" },
            { "SkyGlow",   "#7FB2FF", "#FFFFFF", "#C29BFF" },
            { "Ridge1",    "#1B3484", "#B4CBF8", "#36206E" },
            { "Ridge2",    "#11225C", "#93B2F0", "#24154D" },
            { "Ridge3",    "#0A1538", "#7096E4", "#170C34" },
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

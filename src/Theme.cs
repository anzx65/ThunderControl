using System;
using System.Windows;
using System.Windows.Media;

namespace ThunderControl
{
    public static class Theme
    {
        // Obsidian Dark Palette
        public static readonly Color BgBaseColor       = Color.FromRgb(0x0B, 0x0F, 0x17);
        public static readonly Color BgSidebarColor    = Color.FromRgb(0x0E, 0x14, 0x20);
        public static readonly Color BgCardColor       = Color.FromRgb(0x13, 0x1B, 0x29);
        public static readonly Color BgCardHoverColor  = Color.FromRgb(0x1A, 0x24, 0x36);
        public static readonly Color BgInputColor      = Color.FromRgb(0x0F, 0x16, 0x23);
        public static readonly Color BorderColor       = Color.FromRgb(0x22, 0x2E, 0x42);
        public static readonly Color BorderStrongColor = Color.FromRgb(0x2F, 0x40, 0x5C);

        public static readonly Color TextPrimaryColor   = Color.FromRgb(0xEC, 0xF2, 0xFA);
        public static readonly Color TextSecondaryColor = Color.FromRgb(0x94, 0xA3, 0xB8);
        public static readonly Color TextMutedColor     = Color.FromRgb(0x64, 0x74, 0x8B);

        public static readonly Color CyanColor    = Color.FromRgb(0x00, 0xD4, 0xFF);
        public static readonly Color BlueColor    = Color.FromRgb(0x3B, 0x82, 0xF6);
        public static readonly Color EmeraldColor = Color.FromRgb(0x10, 0xB9, 0x81);
        public static readonly Color AmberColor   = Color.FromRgb(0xF5, 0x9E, 0x0B);
        public static readonly Color CrimsonColor = Color.FromRgb(0xEF, 0x44, 0x44);
        public static readonly Color PurpleColor  = Color.FromRgb(0x8B, 0x5C, 0xF6);

        public static readonly SolidColorBrush BgBase       = Freeze(new SolidColorBrush(BgBaseColor));
        public static readonly SolidColorBrush BgSidebar    = Freeze(new SolidColorBrush(BgSidebarColor));
        public static readonly SolidColorBrush BgCard       = Freeze(new SolidColorBrush(BgCardColor));
        public static readonly SolidColorBrush BgCardHover  = Freeze(new SolidColorBrush(BgCardHoverColor));
        public static readonly SolidColorBrush BgInput      = Freeze(new SolidColorBrush(BgInputColor));
        public static readonly SolidColorBrush Border       = Freeze(new SolidColorBrush(BorderColor));
        public static readonly SolidColorBrush BorderStrong = Freeze(new SolidColorBrush(BorderStrongColor));

        public static readonly SolidColorBrush TextPrimary   = Freeze(new SolidColorBrush(TextPrimaryColor));
        public static readonly SolidColorBrush TextSecondary = Freeze(new SolidColorBrush(TextSecondaryColor));
        public static readonly SolidColorBrush TextMuted     = Freeze(new SolidColorBrush(TextMutedColor));

        public static readonly SolidColorBrush Cyan    = Freeze(new SolidColorBrush(CyanColor));
        public static readonly SolidColorBrush Blue    = Freeze(new SolidColorBrush(BlueColor));
        public static readonly SolidColorBrush Emerald = Freeze(new SolidColorBrush(EmeraldColor));
        public static readonly SolidColorBrush Amber   = Freeze(new SolidColorBrush(AmberColor));
        public static readonly SolidColorBrush Crimson = Freeze(new SolidColorBrush(CrimsonColor));
        public static readonly SolidColorBrush Purple  = Freeze(new SolidColorBrush(PurpleColor));

        public static readonly FontFamily UiFont = new FontFamily("Microsoft YaHei UI, Segoe UI, sans-serif");
        public static readonly FontFamily MonoFont = new FontFamily("Cascadia Mono, Consolas, monospace");

        private static T Freeze<T>(T obj) where T : Freezable
        {
            obj.Freeze();
            return obj;
        }

        public static SolidColorBrush AlphaBrush(Color c, byte alpha)
        {
            var b = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
            b.Freeze();
            return b;
        }

        public static Color TempColor(int tempC)
        {
            if (tempC <= 0) return TextMutedColor;
            if (tempC < 60) return CyanColor;
            if (tempC < 78) return EmeraldColor;
            if (tempC < 88) return AmberColor;
            return CrimsonColor;
        }

        // Crisp 24x24 vector icon path strings
        public const string IconDashboard = "M3,3 H10 V10 H3 Z M14,3 H21 V10 H14 Z M3,14 H10 V21 H3 Z M14,14 H21 V21 H14 Z";
        public const string IconBolt      = "M13,2 L4,14 H11 L10,22 L20,9 H13 Z";
        public const string IconFan       = "M12,12 m-2.2,0 a2.2,2.2 0 1,0 4.4,0 a2.2,2.2 0 1,0 -4.4,0 M12,2 C15,2 16,5 14,9 C11,8 9,5 12,2 Z M22,12 C22,15 19,16 15,14 C16,11 19,9 22,12 Z M12,22 C9,22 8,19 10,15 C13,16 15,19 12,22 Z M2,12 C2,9 5,8 9,10 C8,13 5,15 2,12 Z";
        public const string IconLed       = "M12,3 A9,9 0 0,0 3,12 C3,16 6,19 9,19 C10.1,19 11,18.1 11,17 C11,16.5 10.8,16 10.5,15.6 C10.2,15.2 10,14.7 10,14.2 C10,13.1 10.9,12.2 12,12.2 H14.5 C18.1,12.2 21,9.6 21,6.5 C21,4.6 17,3 12,3 Z";
        public const string IconSettings  = "M12,8 A4,4 0 1,0 12,16 A4,4 0 1,0 12,8 Z M19.4,13 A7.6,7.6 0 0,0 19.4,11 L21.5,9.4 L19.5,5.9 L17,6.9 A7.4,7.4 0 0,0 15.2,5.9 L14.8,3.2 H10.8 L10.4,5.9 A7.4,7.4 0 0,0 8.6,6.9 L6.1,5.9 L4.1,9.4 L6.2,11 A7.6,7.6 0 0,0 6.2,13 L4.1,14.6 L6.1,18.1 L8.6,17.1 A7.4,7.4 0 0,0 10.4,18.1 L10.8,20.8 H14.8 L15.2,18.1 A7.4,7.4 0 0,0 17,17.1 L19.5,18.1 L21.5,14.6 Z";
        public const string IconLock      = "M6,10 V8 A6,6 0 0,1 18,8 V10 H19 A1,1 0 0,1 20,11 V20 A1,1 0 0,1 19,21 H5 A1,1 0 0,1 4,20 V11 A1,1 0 0,1 5,10 Z M8,10 H16 V8 A4,4 0 0,0 8,8 Z";
        public const string IconPower     = "M12,2 V11 M7.05,5.64 A8,8 0 1,0 16.95,5.64";
        public const string IconOptimize  = "M4,6 H20 V8 H4 Z M4,11 H14 V13 H4 Z M4,16 H10 V18 H4 Z M18,11 L22,15 L18,19 V16 H14 V14 H18 Z";
    }
}

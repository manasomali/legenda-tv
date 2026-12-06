using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows.Forms;
using Microsoft.Win32;

namespace LegendaTV
{
    // Window colors. Follows the Windows app mode (light or dark); high contrast uses the system colors.
    sealed class Theme
    {
        public bool IsDark;
        public Color Background, Surface, SurfaceHover, Border, BorderStrong, Text, Muted, Track;
        public Color Accent, AccentHover, AccentPressed, OnAccent, AccentText, AccentSoft;
        public Color Success, Warning, Danger;

        public static Theme FromSystem()
        {
            if (SystemInformation.HighContrast) return HighContrast();
            return AppsUseDarkMode() ? Dark() : Light();
        }

        public static Theme Light()
        {
            return new Theme
            {
                Background = Rgb(0xF3F4F6),
                Surface = Rgb(0xFFFFFF),
                SurfaceHover = Rgb(0xF6F6FC),
                Border = Rgb(0xE3E5E9),
                BorderStrong = Rgb(0xC3C7CF),
                Text = Rgb(0x1C1F24),
                Muted = Rgb(0x5E6672),
                Track = Rgb(0xE6E8EC),
                Accent = Rgb(0x4F46E5),
                AccentHover = Rgb(0x4338CA),
                AccentPressed = Rgb(0x3730A3),
                OnAccent = Rgb(0xFFFFFF),
                AccentText = Rgb(0x4F46E5),
                AccentSoft = Rgb(0xEEF0FF),
                Success = Rgb(0x1A7F37),
                Warning = Rgb(0x9A6700),
                Danger = Rgb(0xCF222E),
            };
        }

        public static Theme Dark()
        {
            return new Theme
            {
                IsDark = true,
                Background = Rgb(0x17181C),
                Surface = Rgb(0x212328),
                SurfaceHover = Rgb(0x292B32),
                Border = Rgb(0x2F3238),
                BorderStrong = Rgb(0x4A4F57),
                Text = Rgb(0xE8EAED),
                Muted = Rgb(0xA0A6AF),
                Track = Rgb(0x34373E),
                Accent = Rgb(0x5850EC),
                AccentHover = Rgb(0x6B64F0),
                AccentPressed = Rgb(0x4F46E5),
                OnAccent = Rgb(0xFFFFFF),
                AccentText = Rgb(0xA5B4FC),
                AccentSoft = Rgb(0x2A2C45),
                Success = Rgb(0x3FB950),
                Warning = Rgb(0xD29922),
                Danger = Rgb(0xF85149),
            };
        }

        static Theme HighContrast()
        {
            return new Theme
            {
                Background = SystemColors.Window,
                Surface = SystemColors.Window,
                SurfaceHover = SystemColors.Window,
                Border = SystemColors.WindowText,
                BorderStrong = SystemColors.WindowText,
                Text = SystemColors.WindowText,
                Muted = SystemColors.WindowText,
                Track = SystemColors.GrayText,
                Accent = SystemColors.Highlight,
                AccentHover = SystemColors.Highlight,
                AccentPressed = SystemColors.Highlight,
                OnAccent = SystemColors.HighlightText,
                AccentText = SystemColors.HotTrack,
                AccentSoft = SystemColors.Window,
                Success = SystemColors.WindowText,
                Warning = SystemColors.WindowText,
                Danger = SystemColors.WindowText,
            };
        }

        static Color Rgb(int rgb)
        {
            return Color.FromArgb(unchecked((int)0xFF000000) | rgb);
        }

        static bool AppsUseDarkMode()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object value = key == null ? null : key.GetValue("AppsUseLightTheme");
                    return value is int && (int)value == 0;
                }
            }
            catch (SecurityException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
            catch (IOException)
            {
                return false;
            }
        }
    }

    // DPI scale, fonts and the app icon. The process is system-DPI aware (Program.Main), so pixel sizes are scaled by hand.
    static class Ui
    {
        public static readonly float Scale;
        static readonly HashSet<string> Families = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        static Ui()
        {
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) Scale = g.DpiX / 96f;
            using (var installed = new InstalledFontCollection())
            {
                foreach (FontFamily family in installed.Families)
                {
                    Families.Add(family.Name);
                    family.Dispose();
                }
            }
        }

        public static int S(float pixels)
        {
            return (int)Math.Round(pixels * Scale);
        }

        // The first installed family; without any, the system font with the fallback style.
        public static Font CreateFont(float points, FontStyle fallbackStyle, params string[] families)
        {
            foreach (string name in families)
            {
                if (Families.Contains(name)) return new Font(name, points);
            }
            string system;
            using (Font font = SystemFonts.MessageBoxFont) system = font.Name;
            return new Font(system, points, fallbackStyle);
        }

        // Segoe Fluent Icons (Windows 11) or Segoe MDL2 Assets (Windows 10); null when neither is installed.
        public static Font CreateIconFont(float points)
        {
            foreach (string name in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
            {
                if (Families.Contains(name)) return new Font(name, points);
            }
            return null;
        }

        // build.cmd embeds the icon twice: as the .exe icon and as this resource, for the window.
        public static Icon LoadAppIcon()
        {
            using (Stream stream = typeof(Ui).Assembly.GetManifestResourceStream("LegendaTV.ico"))
                return stream == null ? null : new Icon(stream);
        }
    }

    static class Native
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd, string subAppName, string subIdList);

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHFileOperation(ref SHFILEOPSTRUCT operation);

        // Sends a file to the Recycle Bin without any dialog. Drives without one (pen drives,
        // network folders) delete it for good. False if the file is still there.
        public static bool Recycle(string path)
        {
            const uint FO_DELETE = 3;
            const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400;
            var operation = new SHFILEOPSTRUCT
            {
                wFunc = FO_DELETE,
                // A list of paths, each ending in a null and the list in another.
                pFrom = Path.GetFullPath(path) + "\0\0",
                fFlags = FOF_SILENT | FOF_NOCONFIRMATION | FOF_ALLOWUNDO | FOF_NOERRORUI,
            };
            int code = SHFileOperation(ref operation);
            return code == 0 && !operation.fAnyOperationsAborted && !File.Exists(path);
        }

        // Shows the last line of a multiline text box, with or without focus.
        public static void ScrollToBottom(Control control)
        {
            const int WM_VSCROLL = 0x115, SB_BOTTOM = 7;
            SendMessage(control.Handle, WM_VSCROLL, (IntPtr)SB_BOTTOM, IntPtr.Zero);
        }

        // DWMWA_USE_IMMERSIVE_DARK_MODE is 20 since Windows 10 20H1 and was 19 before it.
        public static void UseDarkTitleBar(IntPtr hwnd)
        {
            int on = 1;
            if (DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, 19, ref on, sizeof(int));
        }

        // Dark scroll bars (Windows 10 1809 and later; older versions ignore it).
        public static void UseDarkScrollBars(IntPtr hwnd)
        {
            SetWindowTheme(hwnd, "DarkMode_Explorer", null);
        }
    }
}

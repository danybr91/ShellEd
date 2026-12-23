using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ShellEd
{
    internal enum AppThemeKind
    {
        Light,
        Dark,
        HighContrast
    }

    /// <summary>Aplica a toda la aplicación el tema de Windows, también cuando cambia con ShellEd abierto.</summary>
    internal static class AppTheme
    {
        internal const string SettingsKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        internal const string SettingName = "AppsUseLightTheme";
        private const int ImmersiveDarkMode = 20;

        /// <summary>Colores por nombre: tema claro, tema oscuro y contraste alto.</summary>
        private static readonly (string Key, string Light, string Dark, Func<Color> HighContrast)[] Palette =
        {
            ("WindowSurface", "#F3F4F6", "#202020", () => SystemColors.WindowColor),
            ("Surface", "#FFFFFF", "#2B2B2B", () => SystemColors.WindowColor),
            ("ModernSurface", "#FAFAFA", "#2C2C2C", () => SystemColors.WindowColor),
            ("CodeSurface", "#F8F9FA", "#232323", () => SystemColors.WindowColor),
            ("LoadingSurface", "#EFFFFFFF", "#EF202020", () => SystemColors.WindowColor),
            ("Hover", "#EAF2FF", "#36424F", () => SystemColors.WindowColor),
            ("HoverLine", "#7FA6CE", "#7FA6CE", () => SystemColors.HighlightColor),
            ("Pressed", "#DCE6F2", "#3E4E60", () => SystemColors.WindowColor),
            ("Ink", "#202124", "#F2F2F2", () => SystemColors.WindowTextColor),
            ("SoftInk", "#525E70", "#C5CAD1", () => SystemColors.WindowTextColor),
            ("Muted", "#626B77", "#ADB3BC", () => SystemColors.WindowTextColor),
            ("Line", "#D9DDE3", "#454A51", () => SystemColors.WindowTextColor),
            ("FieldLine", "#CDD2D9", "#6A717A", () => SystemColors.WindowTextColor),
            ("GridLine", "#E3E7ED", "#3D4147", () => SystemColors.WindowTextColor),
            ("Accent", "#1F4F82", "#2F6EAD", () => SystemColors.HighlightColor),
            ("AccentHover", "#193F68", "#25588B", () => SystemColors.HighlightColor),
            ("AccentInk", "#FFFFFF", "#FFFFFF", () => SystemColors.HighlightTextColor),
            ("AccentLine", "#1F4F82", "#7CB8F2", () => SystemColors.HighlightColor),
            ("DangerFill", "#B42318", "#B42318", () => SystemColors.HighlightColor),
            ("DangerInk", "#B42318", "#FFB0A7", () => SystemColors.WindowTextColor),
            ("WarningInk", "#B54708", "#FFB366", () => SystemColors.WindowTextColor),
            ("WarningFill", "#FFF7E6", "#3D2E14", () => SystemColors.WindowColor),
            ("WarningLine", "#F0B55A", "#8A6524", () => SystemColors.WindowTextColor),
            ("WarningBadge", "#B54708", "#B54708", () => SystemColors.HighlightColor),
            ("WarningText", "#7A2E0E", "#FFD9B0", () => SystemColors.WindowTextColor),
            ("OkFill", "#EAF7EE", "#1B3524", () => SystemColors.WindowColor),
            ("OkLine", "#A9D6B5", "#3C6B4B", () => SystemColors.WindowTextColor),
            ("OkBadge", "#2D7D46", "#2D7D46", () => SystemColors.HighlightColor),
            ("OkText", "#255C35", "#B5E6C4", () => SystemColors.WindowTextColor),
            ("ExtendedFill", "#FFD54F", "#6B5200", () => SystemColors.WindowColor),
            ("ExtendedLine", "#C28B00", "#A88413", () => SystemColors.WindowTextColor),
            ("ExtendedInk", "#392900", "#FFF1C2", () => SystemColors.WindowTextColor),
            ("TagInk", "#624600", "#F0CF7A", () => SystemColors.WindowTextColor),
            ("SyntaxExecutable", "#FFE8C2", "#5C4316", () => SystemColors.WindowColor),
            ("SyntaxExecutableLine", "#E5C78F", "#8A6A2E", () => SystemColors.WindowTextColor),
            ("SyntaxParameter", "#DCEBFA", "#24425F", () => SystemColors.WindowColor),
            ("SyntaxParameterLine", "#B7CEE5", "#3F6285", () => SystemColors.WindowTextColor),
            ("SyntaxQuoted", "#DDF3E8", "#1F4A35", () => SystemColors.WindowColor),
            ("SyntaxQuotedLine", "#B9DCC9", "#3B7257", () => SystemColors.WindowTextColor),
            ("SyntaxUnclosed", "#F4CCCC", "#6B2A2A", () => SystemColors.WindowColor),
            ("SyntaxUnclosedLine", "#E1AAAA", "#9A4A4A", () => SystemColors.WindowTextColor),
            ("ScrollThumb", "#B4BAC2", "#6A717A", () => SystemColors.WindowTextColor),
            ("ScrollThumbHover", "#8A929C", "#949BA5", () => SystemColors.HighlightColor)
        };

        /// <summary>Colores del sistema que usan las plantillas de Windows y que en oscuro hay que cambiar.</summary>
        private static readonly (ResourceKey Key, string Source)[] DarkSystemBrushes =
        {
            (SystemColors.ControlBrushKey, "WindowSurface"), (SystemColors.ControlTextBrushKey, "Ink"),
            (SystemColors.WindowBrushKey, "Surface"), (SystemColors.WindowTextBrushKey, "Ink"),
            (SystemColors.GrayTextBrushKey, "Muted"),
            (SystemColors.InactiveSelectionHighlightBrushKey, "Pressed"), (SystemColors.InactiveSelectionHighlightTextBrushKey, "Ink")
        };

        /// <summary>Marca las ventanas cuya barra de título sigue el tema.</summary>
        public static readonly DependencyProperty HasThemedTitleBarProperty = DependencyProperty.RegisterAttached(
            "HasThemedTitleBar", typeof(bool), typeof(AppTheme), new PropertyMetadata(false, HasThemedTitleBarChanged));

        private static ResourceDictionary colors;

        public static AppThemeKind Current { get; private set; }

        /// <summary>Avisa a lo que no puede enlazar sus colores.</summary>
        public static event Action Changed;

        public static bool GetHasThemedTitleBar(DependencyObject window) => (bool)window.GetValue(HasThemedTitleBarProperty);

        public static void SetHasThemedTitleBar(DependencyObject window, bool value) => window.SetValue(HasThemedTitleBarProperty, value);

        /// <summary>Carga los estilos y empieza a seguir el tema. Debe llamarse antes de crear ninguna ventana.</summary>
        public static void Initialize()
        {
            Apply(Detect());
            Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("/ShellEd;component/Styles/ControlStyles.xaml", UriKind.Relative)
            });
            Dispatcher dispatcher = Application.Current.Dispatcher;
            SystemEvents.UserPreferenceChanged += (sender, e) =>
            {
                // El aviso llega por otro hilo, y a veces antes de que WPF vuelva a leer los colores.
                if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color
                    or UserPreferenceCategory.Accessibility or UserPreferenceCategory.VisualStyle)
                {
                    dispatcher.BeginInvoke(DispatcherPriority.Background, Refresh);
                }
            };
        }

        /// <summary>Vuelve a consultar el tema de Windows.</summary>
        internal static void Refresh()
        {
            AppThemeKind kind = Detect();
            if (kind != Current || kind == AppThemeKind.HighContrast) Apply(kind);
        }

        internal static AppThemeKind Detect()
        {
            if (SystemParameters.HighContrast) return AppThemeKind.HighContrast;
            using RegistryKey key = Registry.CurrentUser.OpenSubKey(SettingsKey);
            return key?.GetValue(SettingName) is 0 ? AppThemeKind.Dark : AppThemeKind.Light;
        }

        internal static void Apply(AppThemeKind kind)
        {
            var updated = new ResourceDictionary();
            foreach ((string key, Color color) in GetColors(kind))
            {
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                updated[key] = brush;
            }
            if (kind == AppThemeKind.Dark)
            {
                foreach ((ResourceKey key, string source) in DarkSystemBrushes) updated[key] = updated[source];
            }

            // Se añade la nueva antes de quitar la anterior para que ningún color falte entre medias.
            var dictionaries = Application.Current.Resources.MergedDictionaries;
            dictionaries.Insert(0, updated);
            if (colors != null) dictionaries.Remove(colors);
            colors = updated;
            Current = kind;
            foreach (Window window in Application.Current.Windows)
            {
                if (GetHasThemedTitleBar(window)) UpdateTitleBar(window);
            }
            Changed?.Invoke();
        }

        internal static IEnumerable<(string Key, Color Color)> GetColors(AppThemeKind kind)
        {
            foreach (var (key, light, dark, highContrast) in Palette)
            {
                yield return (key, kind == AppThemeKind.HighContrast ? highContrast()
                    : (Color)ColorConverter.ConvertFromString(kind == AppThemeKind.Dark ? dark : light));
            }
        }

        public static Brush GetBrush(string key) => (Brush)colors?[key];

        private static void HasThemedTitleBarChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        {
            if (sender is not Window window || !(bool)e.NewValue) return;
            window.SourceInitialized += (source, args) => UpdateTitleBar(window);
            UpdateTitleBar(window);
        }

        private static void UpdateTitleBar(Window window)
        {
            IntPtr handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return;
            int isDark = Current == AppThemeKind.Dark ? 1 : 0;
            // Las versiones de Windows que no lo admiten devuelven un error y dejan la barra clara.
            _ = DwmSetWindowAttribute(handle, ImmersiveDarkMode, ref isDark, sizeof(int));
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    }
}

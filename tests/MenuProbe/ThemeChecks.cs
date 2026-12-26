using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static ShellEd.Probe.Program;

namespace ShellEd.Probe
{
    /// <summary>Tema claro, oscuro y contraste alto, sin cambiar el tema de Windows.</summary>
    internal static class ThemeChecks
    {
        private static readonly string[] Surfaces = { "WindowSurface", "Surface", "ModernSurface" };

        /// <summary>Texto y fondo que salen juntos en alguna ventana.</summary>
        private static readonly (string Ink, string[] Fills)[] Pairs =
        {
            ("Ink", new[] { "WindowSurface", "Surface", "ModernSurface", "CodeSurface", "Hover", "Pressed", "LoadingSurface", "ExtendedFill",
                "SyntaxExecutable", "SyntaxParameter", "SyntaxQuoted", "SyntaxUnclosed" }),
            ("SoftInk", Surfaces.Append("Hover").ToArray()), ("Muted", Surfaces.Append("LoadingSurface").ToArray()),
            ("AccentInk", new[] { "Accent", "AccentHover", "DangerFill", "WarningBadge", "OkBadge" }),
            ("DangerInk", Surfaces.Append("Pressed").ToArray()), ("WarningInk", Surfaces),
            ("WarningText", new[] { "WarningFill" }), ("OkText", new[] { "OkFill" }), ("ExtendedInk", new[] { "ExtendedFill" }),
            ("TagInk", new[] { "Surface", "ModernSurface", "Pressed", "ExtendedFill" })
        };

        public static void Run()
        {
            using var registry = new TestRegistry();
            using var folder = new TestFolder();
            Check("Sin el valor de Windows, claro", AppTheme.Detect() == AppThemeKind.Light);
            AppTheme.Refresh();

            foreach (AppThemeKind kind in new[] { AppThemeKind.Light, AppThemeKind.Dark })
            {
                Dictionary<string, Color> colors = AppTheme.GetColors(kind).ToDictionary(item => item.Key, item => item.Color);
                string failed = string.Join(", ", Pairs.SelectMany(pair => pair.Fills.Select(fill => (pair.Ink, Fill: fill, Ratio: GetContrast(colors[pair.Ink], colors[fill]))))
                    .Where(item => item.Ratio < 4.5).Select(item => $"{item.Ink} sobre {item.Fill} {item.Ratio:0.00}"));
                Check($"Texto legible en {kind}: 4,5 o más {failed}", failed.Length == 0);
            }

            var driver = ModernEditorChecks.CreateDriver(new ModernServiceChecks.Context(folder.Path));
            var window = driver.Window;
            Check("La ventana usa el fondo claro", GetColor(window.Background) == "#FFF3F4F6");
            SetWindowsTheme(isLight: false);
            AppTheme.Refresh();
            Check("Al cambiar Windows a oscuro, cambia sin reiniciar", AppTheme.Current == AppThemeKind.Dark && GetColor(window.Background) == "#FF202020" && GetColor(window.Foreground) == "#FFF2F2F2");
            Check("También los colores de las plantillas de Windows", GetColor((Brush)window.FindResource(SystemColors.ControlBrushKey)) == "#FF202020");

            var dialog = new MessageDialog("¿Guardar?", "Prueba", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.None);
            var buttons = ((Panel)dialog.FindName("Buttons")).Children.Cast<Button>().ToList();
            Check("Los mensajes siguen el tema y Esc no hace nada", GetColor(dialog.Background) == "#FF202020" && buttons.Select(button => (string)button.Content).SequenceEqual(new[] { "Sí", "No", "Cancelar" })
                && buttons[0].IsDefault && buttons[2].IsCancel);
            Check("El mensaje de No por omisión lo respeta", ((Panel)new MessageDialog("a", "b", MessageBoxButton.YesNo, MessageBoxImage.None, MessageBoxResult.No).FindName("Buttons")).Children.Cast<Button>().Last().IsDefault);

            AppTheme.Apply(AppThemeKind.HighContrast);
            Check("El contraste alto usa los colores del sistema", GetColor(window.Background) == SystemColors.WindowColor.ToString()
                && ((SolidColorBrush)AppTheme.GetBrush("AccentInk")).Color == SystemColors.HighlightTextColor);
            Check("Ninguna ventana lleva colores fijos", FindFixedColors() == "");
            SetWindowsTheme(isLight: true);
            AppTheme.Refresh();
            Check("Y vuelve a claro", GetColor(window.Background) == "#FFF3F4F6" && !Application.Current.Resources.Contains(SystemColors.ControlBrushKey)
                && Application.Current.Resources.MergedDictionaries.Count == 2);
        }

        private static string FindFixedColors()
        {
            var assembly = typeof(AppTheme).Assembly;
            using var stream = assembly.GetManifestResourceStream(assembly.GetName().Name + ".g.resources");
            using var reader = new System.Resources.ResourceReader(stream);
            var found = new List<string>();
            foreach (System.Collections.DictionaryEntry item in reader)
            {
                if (!((string)item.Key).EndsWith(".baml", StringComparison.Ordinal)) continue;
                using var content = new System.IO.MemoryStream();
                ((System.IO.Stream)item.Value).CopyTo(content);
                string text = System.Text.Encoding.UTF8.GetString(content.ToArray());
                found.AddRange(System.Text.RegularExpressions.Regex.Matches(text, "#[0-9A-F]{6}(?![0-9A-F])").Select(match => match.Value).Where(color => color != "#000000")
                    .Select(color => item.Key + ": " + color));
            }
            string result = string.Join(", ", found);
            if (result.Length > 0) Console.WriteLine(result);
            return result;
        }

        private static void SetWindowsTheme(bool isLight)
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(AppTheme.SettingsKey);
            key.SetValue(AppTheme.SettingName, isLight ? 1 : 0);
        }

        private static string GetColor(Brush brush) => (brush as SolidColorBrush)?.Color.ToString();

        private static double GetContrast(Color first, Color second)
        {
            double a = GetLuminance(first), b = GetLuminance(second);
            return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
        }

        private static double GetLuminance(Color color)
        {
            static double Channel(byte value)
            {
                double part = value / 255.0;
                return part <= 0.04045 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
        }
    }
}

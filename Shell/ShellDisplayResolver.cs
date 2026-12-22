using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ShellEd
{
    /// <summary>Resuelve nombres e iconos que Windows muestra para elementos del Shell.</summary>
    internal static class ShellDisplayResolver
    {
        private const uint ShgfiIcon = 0x000000100;
        private const uint ShgfiSmallIcon = 0x000000001;
        private const uint ShgfiUseFileAttributes = 0x000000010;
        private const uint FileAttributeNormal = 0x00000080;
        private const uint FileAttributeDirectory = 0x00000010;

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SHLoadIndirectString(string source, StringBuilder output, uint outputLength, IntPtr reserved);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SHDefExtractIconW(string iconFile, int iconIndex, uint flags,
            out IntPtr largeIcon, out IntPtr smallIcon, uint iconSize);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr SHGetFileInfoW(string path, uint fileAttributes,
            out ShellFileInfo fileInfo, uint fileInfoSize, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr icon);

        [DllImport("ole32.dll")]
        private static extern int CoInitializeEx(IntPtr reserved, uint coInit);

        [DllImport("ole32.dll")]
        private static extern void CoUninitialize();

        public static string ResolveName(string rawName, string verbName)
        {
            string value = ResolveText(rawName);
            if (String.IsNullOrWhiteSpace(value))
            {
                value = ResolveFallbackVerb(verbName);
            }

            return value.Replace("&&", "\0").Replace("&", String.Empty).Replace("\0", "&").Trim();
        }

        public static void LoadIconAsync(MenuEntry entry)
        {
            string iconLocation = entry.Icon;
            string executable = entry.Executable;
            MenuEntryKind kind = entry.Kind;
            if (String.IsNullOrWhiteSpace(iconLocation))
            {
                entry.DisplayIcon = null;
                return;
            }

            Task.Run(() => GetIcon(iconLocation, executable, kind == MenuEntryKind.Menu))
                .ContinueWith(task =>
                {
                    if (task.Status != TaskStatus.RanToCompletion || task.Result == null)
                    {
                        return;
                    }

                    Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Background,
                        new Action(() =>
                        {
                            if (String.Equals(entry.Icon, iconLocation, StringComparison.Ordinal)
                                && String.Equals(entry.Executable, executable, StringComparison.Ordinal)
                                && entry.Kind == kind)
                            {
                                entry.DisplayIcon = task.Result;
                            }
                        }));
                }, TaskScheduler.Default);
        }

        private static string ResolveText(string rawName)
        {
            if (String.IsNullOrWhiteSpace(rawName))
            {
                return null;
            }

            StringBuilder buffer = new StringBuilder(1024);
            int result = SHLoadIndirectString(rawName, buffer, (uint)buffer.Capacity, IntPtr.Zero);
            if (result >= 0 && buffer.Length > 0)
            {
                return buffer.ToString();
            }

            return rawName.StartsWith("@", StringComparison.Ordinal) ? null : rawName;
        }

        private static string ResolveFallbackVerb(string verbName)
        {
            string verb = (verbName ?? String.Empty).Trim();
            switch (verb.ToLowerInvariant())
            {
                case "open": return "Abrir";
                case "edit": return "Editar";
                case "print": return "Imprimir";
                case "explore": return "Explorar";
                case "find": return "Buscar";
                case "runas": return "Ejecutar como administrador";
                case "properties": return "Propiedades";
                case "delete": return "Eliminar";
                case "rename": return "Cambiar nombre";
                case "copy": return "Copiar";
                case "cut": return "Cortar";
                case "shell": return "Menú";
                default:
                    string words = Regex.Replace(verb.Replace('_', ' ').Replace('-', ' '), "(?<=[a-z])(?=[A-Z])", " ");
                    return CultureInfo.GetCultureInfo("es-ES").TextInfo.ToTitleCase(words.ToLowerInvariant());
            }
        }

        private static ImageSource GetIcon(string iconLocation, string executable, bool isMenu)
        {
            executable = Environment.ExpandEnvironmentVariables(executable?.Trim().Trim('"') ?? String.Empty);
            bool initializedCom = CoInitializeEx(IntPtr.Zero, 0x2) >= 0;
            try
            {
                ImageSource icon = ExtractRegisteredIcon(iconLocation);
                if (icon != null)
                {
                    return icon;
                }

                if (!String.IsNullOrWhiteSpace(executable))
                {
                    icon = GetFileIcon(executable, 0, false);
                    if (icon != null)
                    {
                        return icon;
                    }
                }

                if (isMenu)
                {
                    string windowsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                    return GetFileIcon(windowsFolder, FileAttributeDirectory, true);
                }

                return GetFileIcon(".exe", FileAttributeNormal, true);
            }
            catch
            {
                return null;
            }
            finally
            {
                if (initializedCom)
                {
                    CoUninitialize();
                }
            }
        }

        private static ImageSource ExtractRegisteredIcon(string iconLocation)
        {
            if (String.IsNullOrWhiteSpace(iconLocation))
            {
                return null;
            }

            string value = Environment.ExpandEnvironmentVariables(iconLocation.Trim().Trim('"'));
            if (value.StartsWith("@", StringComparison.Ordinal))
            {
                value = value.Substring(1);
            }

            int iconIndex = 0;
            int separator = value.LastIndexOf(',');
            if (separator > 0 && Int32.TryParse(value.Substring(separator + 1).Trim(), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int parsedIndex))
            {
                iconIndex = parsedIndex;
                value = value.Substring(0, separator).Trim().Trim('"');
            }

            value = Environment.ExpandEnvironmentVariables(value);
            int result = SHDefExtractIconW(value, iconIndex, 0, out IntPtr largeIcon, out IntPtr smallIcon,
                (16u << 16) | 32u);
            try
            {
                if (result < 0)
                {
                    return null;
                }

                IntPtr selectedIcon = smallIcon != IntPtr.Zero ? smallIcon : largeIcon;
                return selectedIcon == IntPtr.Zero ? null : ToImageSource(selectedIcon);
            }
            finally
            {
                if (smallIcon != IntPtr.Zero)
                {
                    DestroyIcon(smallIcon);
                }
                if (largeIcon != IntPtr.Zero && largeIcon != smallIcon)
                {
                    DestroyIcon(largeIcon);
                }
            }
        }

        private static ImageSource GetFileIcon(string path, uint attributes, bool useFileAttributes)
        {
            ShellFileInfo fileInfo;
            uint flags = ShgfiIcon | ShgfiSmallIcon;
            if (useFileAttributes)
            {
                flags |= ShgfiUseFileAttributes;
            }

            IntPtr result = SHGetFileInfoW(path, attributes, out fileInfo,
                (uint)Marshal.SizeOf<ShellFileInfo>(), flags);
            if (result == IntPtr.Zero || fileInfo.Icon == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                return ToImageSource(fileInfo.Icon);
            }
            finally
            {
                DestroyIcon(fileInfo.Icon);
            }
        }

        private static BitmapSource ToImageSource(IntPtr icon)
        {
            BitmapSource source = Imaging.CreateBitmapSourceFromHIcon(icon,
                Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(16, 16));
            source.Freeze();
            return source;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ShellFileInfo
        {
            public IntPtr Icon;
            public int IconIndex;
            public uint Attributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string DisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string TypeName;
        }
    }
}

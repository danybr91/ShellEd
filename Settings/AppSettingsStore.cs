using Microsoft.Win32;

namespace ShellEd
{
    /// <summary>Carga y guarda las opciones de la aplicación.</summary>
    internal static class AppSettingsStore
    {
        private const string SettingsPath = @"Software\ShellEd\Settings";

        public static bool LoadShowPreviewIcons()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(SettingsPath))
            {
                return key == null || System.Convert.ToInt32(key.GetValue("ShowPreviewIcons", 1)) != 0;
            }
        }

        public static void SaveShowPreviewIcons(bool showPreviewIcons)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(SettingsPath))
            {
                key.SetValue("ShowPreviewIcons", showPreviewIcons ? 1 : 0, RegistryValueKind.DWord);
            }
        }

        /// <summary>Indica si ya se propuso el certificado del menú moderno, para no insistir en cada arranque.</summary>
        public static bool LoadModernCertificateOffered()
        {
            using RegistryKey key = Registry.CurrentUser.OpenSubKey(SettingsPath);
            return key?.GetValue("ModernCertificateOffered") is 1;
        }

        public static void SaveModernCertificateOffered()
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(SettingsPath);
            key.SetValue("ModernCertificateOffered", 1, RegistryValueKind.DWord);
        }
    }
}

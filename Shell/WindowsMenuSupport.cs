using Microsoft.Win32;
using System;
using System.Security;

namespace ShellEd
{
    internal static class WindowsMenuSupport
    {
        public static bool UsesModernMenu()
        {
            if (!SupportsModernMenu()) return false;

            try
            {
                const string classicOverride = @"HKEY_CURRENT_USER\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32";
                return Registry.GetValue(classicOverride, "", null) is not string value || value.Length != 0;
            }
            catch (Exception error) when (error is SecurityException || error is UnauthorizedAccessException)
            {
                return true;
            }
        }

        public static bool SupportsModernMenu()
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return false;

            try
            {
                return string.Equals(Registry.GetValue(
                    @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\ProductOptions",
                    "ProductType", null) as string, "WinNT", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception error) when (error is SecurityException || error is UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}

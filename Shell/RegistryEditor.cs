using Microsoft.Win32;
using System;
using System.Diagnostics;

namespace ShellEd
{
    internal static class RegistryEditor
    {
        private const string HKCU_PREFIX = @"Software\Classes";
        private const string DIRECTORY_KEY = @"Directory";
        private static readonly string REGEDIT_PATH = Environment.GetEnvironmentVariable("windir") + @"\regedit.exe";

        internal static void OpenRegedit()
        {
            RegistryKey lastEditedKey = null;
            try
            {
                lastEditedKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Applets\Regedit", true);
                lastEditedKey.SetValue("LastKey", @"HKEY_CURRENT_USER\" + HKCU_PREFIX + @"\" + DIRECTORY_KEY);
                lastEditedKey.Close();
                if (WindowsPrivileges.IsAdministrator())
                {
                    Process.Start(REGEDIT_PATH);
                }
                else
                {
                    ExecuteAsAdmin(REGEDIT_PATH);
                }
            }
            catch (Exception)
            {
                lastEditedKey.Dispose();
            }
        }

        private static void ExecuteAsAdmin(string file)
        {
            Process proc = new Process();
            proc.StartInfo.FileName = file;
            proc.StartInfo.UseShellExecute = true;
            proc.StartInfo.Verb = "runas";
            proc.Start();
        }

    }
}

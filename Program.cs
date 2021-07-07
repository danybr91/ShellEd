using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.Security.Principal;
using System.Windows.Forms;

namespace ShellEd
{
    public struct Item
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public string Icon { get; set; }
        public CMD Command { get; set; }
    }

    public struct CMD
    {
        public string ExePath { get; set; }
        public string Params { get; set; }
    }

    static class Program
    {
        private const string HKCU_PREFIX = @"Software\Classes";
        private const string DIRECTORY_KEY = @"Directory";
        private const string BACKGROUND_DIRECTORY_KEY = @"Directory\Background";
        private static readonly string REGEDIT_PATH = Environment.GetEnvironmentVariable("windir") + @"\regedit.exe";

        /// <summary>
        ///  The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main()
        {
            /*if (Thread.CurrentPrincipal.IsInRole(WindowsBuiltInRole.Administrator.ToString()))
            {*/
            Application.SetHighDpiMode(HighDpiMode.SystemAware);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Addedit());
            /*}
            else {
                throw new Exception("Administrator required");
            }*/
        }


        // TODO orden:
        // http://techoqueries.blogspot.com/2012/08/how-to-change-order-of-options-in.html
        // https://stackoverflow.com/questions/7007852/order-in-the-windows-explorer-context-menu
        // TODO extended
        internal static bool AddItem(Item item)
        {
            RegistryKey directory = null;
            RegistryKey backgroundDirectory = null;
            try
            {
                GetRegistryRoots(out directory, out backgroundDirectory);
                directory = SafeOpenShellSubKey(directory);
                backgroundDirectory = SafeOpenShellSubKey(backgroundDirectory);

                if (CheckIfKeyExists(directory, item.Key) || CheckIfKeyExists(backgroundDirectory, item.Key))
                {
                    throw new Exception("Key name exists. Change the key");
                }
                else {
                    if(WriteToRegistry(directory, item) && WriteToRegistry(backgroundDirectory, item)){
                        return true;
                    }
                    else
                    {
                        RemoveItem(item.Key);
                        return false;
                    }
                    
                }
            }
            catch (Exception e)
            {
                // Rollback
                RemoveItem(item.Key);
                throw e;
            } 
            finally
            {
                directory.Close();
                backgroundDirectory.Close();
            }
        }

        private static bool CheckIfKeyExists(RegistryKey rootKey, string key)
        {
            foreach (string subkey in rootKey.GetSubKeyNames())
            {
                if (subkey.ToLowerInvariant().Equals(key.ToLowerInvariant()))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool WriteToRegistry(RegistryKey rootKey, Item item)
        {
            RegistryKey itemKey = rootKey.CreateSubKey(item.Key);
            itemKey.SetValue("", item.Name);
            if (item.Icon != null && item.Icon.Trim().Length > 0)
            {
                itemKey.SetValue("Icon", SanitizeString(item.Icon), RegistryValueKind.String);
            }
            RegistryKey cmdKey = itemKey.CreateSubKey("command");
            cmdKey.SetValue("", SanitizeString(item.Command.ExePath) + ' ' + item.Command.Params);
            cmdKey.Close();
            itemKey.Close();
            return true;
        }

        internal static Item[] ListItems()
        {
            return null;
        }

        internal static bool RemoveItem(string key)
        {
            GetRegistryRoots(out RegistryKey directory, out RegistryKey backgroundDirectory);
            directory = SafeOpenShellSubKey(directory);
            backgroundDirectory = SafeOpenShellSubKey(backgroundDirectory);

            bool deleted = false;
            if (CheckIfKeyExists(directory, key))
            {
                Registry.ClassesRoot.DeleteSubKeyTree(@"Directory\shell\" + key);
                deleted = true;
            }
            if (CheckIfKeyExists(backgroundDirectory, key))
            {
                Registry.ClassesRoot.DeleteSubKeyTree(@"Directory\Background\shell\" + key);
                deleted = true;
            }
            return deleted;
        }

        internal static void OpenRegedit()
        {
            RegistryKey lastEditedKey = null;
            try
            {
                lastEditedKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Applets\Regedit", true);
                lastEditedKey.SetValue("LastKey", @"HKEY_CURRENT_USER\" + HKCU_PREFIX + @"\" + DIRECTORY_KEY);
                lastEditedKey.Close();
                if (IsAdministrator())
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

        private static void GetRegistryRoots(out RegistryKey directoryRoot, out RegistryKey backgroundDirectoryRoot)
        {
            if (IsAdministrator()) {
                directoryRoot = Registry.ClassesRoot.OpenSubKey(DIRECTORY_KEY, true);
                backgroundDirectoryRoot = Registry.ClassesRoot.OpenSubKey(BACKGROUND_DIRECTORY_KEY, true);
            }
            else
            {
                directoryRoot = Registry.CurrentUser.OpenSubKey(HKCU_PREFIX + @"\" + DIRECTORY_KEY, true);
                backgroundDirectoryRoot = Registry.CurrentUser.OpenSubKey(HKCU_PREFIX + @"\" + BACKGROUND_DIRECTORY_KEY, true);
            }
        }

        private static RegistryKey SafeOpenShellSubKey(RegistryKey root)
        {
            RegistryKey shell;
            if(!CheckIfKeyExists(root, "shell"))
            {
                shell = root.CreateSubKey("shell", RegistryKeyPermissionCheck.ReadWriteSubTree);
            }
            else
            {
                shell = root.OpenSubKey("shell", RegistryKeyPermissionCheck.ReadWriteSubTree);
            }
            return shell;
        }

        private static bool IsAdministrator()
        {
            //bool value to hold our return value
            bool isAdmin;
            WindowsIdentity user = null;
            try
            {
                //get the currently logged in user
                user = WindowsIdentity.GetCurrent();
                WindowsPrincipal principal = new WindowsPrincipal(user);
                isAdmin = principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch (Exception ex)
            {
                isAdmin = false;
            }
            finally
            {
                if (user != null)
                    user.Dispose();
            }
            return isAdmin;
        }

        private static string SanitizeString(string s)
        {
            // Si tiene espacios en blanco, añadimos comillas
            if (s.Trim().Contains(" "))
            {
                return $"\"{s}\"";
            }
            else
            {
                return s;
            }
        }
    }
}

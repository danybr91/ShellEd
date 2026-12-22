using Microsoft.Win32;
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ShellEd.Probe
{
    /// <summary>Redirige el Registro del usuario y las clases a una clave de prueba, solo en este proceso.</summary>
    internal sealed class TestRegistry : IDisposable
    {
        private const string Root = @"Software\ShellEdProbe";
        private static readonly IntPtr ClassesRoot = new(unchecked((int)0x80000000));
        private static readonly IntPtr CurrentUser = new(unchecked((int)0x80000001));
        private readonly string path = Root + "\\" + Guid.NewGuid().ToString("N");
        private readonly RegistryKey user;
        private readonly RegistryKey classes;

        [DllImport("advapi32.dll")]
        private static extern int RegOverridePredefKey(IntPtr key, IntPtr newKey);

        public TestRegistry()
        {
            user = Registry.CurrentUser.CreateSubKey(path);
            classes = user.CreateSubKey(@"Software\Classes");
            Override(CurrentUser, user.Handle.DangerousGetHandle());
            Override(ClassesRoot, classes.Handle.DangerousGetHandle());
            // Las ventanas de prueba no deben proponer el certificado.
            AppSettingsStore.SaveModernCertificateOffered();
        }

        public void Dispose()
        {
            Override(ClassesRoot, IntPtr.Zero);
            Override(CurrentUser, IntPtr.Zero);
            classes.Dispose();
            user.Dispose();
            Registry.CurrentUser.DeleteSubKeyTree(path, false);
            using (RegistryKey root = Registry.CurrentUser.OpenSubKey(Root))
            {
                if (root == null || root.SubKeyCount > 0) return;
            }
            Registry.CurrentUser.DeleteSubKey(Root, false);
        }

        private static void Override(IntPtr key, IntPtr target)
        {
            int result = RegOverridePredefKey(key, target);
            if (result != 0) throw new Win32Exception(result);
        }
    }
}
using Microsoft.Win32;
using System;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;

namespace ShellEd
{
    /// <summary>
    /// Avisa cuando se instala o se quita una aplicación de este usuario. Windows anota cada paquete en una clave del
    /// Registro; si esa clave no existe, no hay avisos y la lista se actualiza con «Refrescar».
    /// </summary>
    internal sealed class PackageChangeWatcher : IDisposable
    {
        internal const string PackagesPath = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
        private const int NotifyName = 0x1;
        private const int NotifyThreadAgnostic = 0x10000000;

        private readonly AutoResetEvent signal = new(false);
        private readonly RegistryKey packages;
        private readonly RegisteredWaitHandle wait;

        [DllImport("advapi32.dll")]
        private static extern int RegNotifyChangeKeyValue(SafeHandle key, bool watchSubtree, int filter, SafeHandle signal, bool asynchronous);

        public PackageChangeWatcher(string path = PackagesPath)
        {
            try
            {
                packages = Registry.CurrentUser.OpenSubKey(path);
            }
            catch (SecurityException)
            {
                // Sin acceso a la clave no hay avisos.
            }

            if (packages == null || !Listen()) return;
            wait = ThreadPool.RegisterWaitForSingleObject(signal, (state, timedOut) =>
            {
                // Se vuelve a escuchar antes de avisar para no perder otro cambio.
                Listen();
                Changed?.Invoke();
            }, null, Timeout.Infinite, false);
        }

        /// <summary>Se produce en un hilo auxiliar, y puede repetirse varias veces por cada aplicación.</summary>
        public event Action Changed;

        public void Dispose()
        {
            Changed = null;
            wait?.Unregister(null);
            packages?.Dispose();
        }

        private bool Listen()
        {
            try
            {
                return RegNotifyChangeKeyValue(packages.Handle, false, NotifyName | NotifyThreadAgnostic, signal.SafeWaitHandle, true) == 0;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }
    }
}

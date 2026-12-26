using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace ShellEd.ExplorerExtension
{
    /// <summary>
    /// Decide cuándo puede cerrarse este proceso. Windows lo cierra a los 5 s de no usarse; aquí se conserva unos minutos
    /// para que la siguiente apertura del menú no tenga que iniciar .NET otra vez, y mientras se abre un programa.
    /// </summary>
    internal static class ProcessLifetime
    {
        private static readonly object Sync = new();
        private static readonly object Anchor = new LifetimeAnchor();
        private static Timer idle;
        private static bool isKept;

        internal static TimeSpan IdleLimit { get; set; } = TimeSpan.FromMinutes(5);

        [DllImport("ole32.dll", PreserveSig = false)]
        private static extern void CoLockObjectExternal([MarshalAs(UnmanagedType.IUnknown)] object target, bool isLocked, bool releases);

        /// <summary>Vuelve a empezar la cuenta desde el último uso.</summary>
        public static void KeepAlive()
        {
            lock (Sync)
            {
                idle ??= new Timer(_ => Expire());
                idle.Change(IdleLimit, Timeout.InfiniteTimeSpan);
                if (isKept) return;
                // Sin esperar: la entrada tiene que contestar cuanto antes.
                _ = SetLock(true);
                isKept = true;
            }
        }

        /// <summary>Impide que se cierre hasta la llamada correspondiente a <see cref="Release"/>.</summary>
        public static void Hold() => SetLock(true).Wait();

        public static void Release() => SetLock(false).Wait();

        /// <summary>
        /// Windows conserva el proceso mientras alguien de fuera use un objeto suyo, y este bloqueo cuenta como tal. Se pone
        /// y se quita desde los hilos de trabajo de .NET porque COM lo anota aparte para el hilo principal.
        /// </summary>
        private static Task SetLock(bool isLocked) => Task.Run(() => CoLockObjectExternal(Anchor, isLocked, true));

        private static void Expire()
        {
            lock (Sync)
            {
                if (!isKept) return;
                isKept = false;
                _ = SetLock(false);
            }
        }
    }

    /// <summary>Objeto que se bloquea; Windows no lo crea nunca.</summary>
    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    internal sealed class LifetimeAnchor
    {
    }
}

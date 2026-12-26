using System;
using System.Diagnostics;
using System.Threading;

namespace ShellEd.ExplorerExtension
{
    /// <summary>
    /// Protege al Explorador, que espera cada respuesta del componente. Los errores se devuelven como código, y si
    /// una llamada se bloquea se cierra este proceso: el Explorador recibe un error y sigue.
    /// </summary>
    internal static class Watchdog
    {
        public const int LimitMilliseconds = 3000;
        private const int Fail = unchecked((int)0x80004005);

        public static int Run(Func<int> action)
        {
            using var timer = new Timer(_ => Process.GetCurrentProcess().Kill(), null, LimitMilliseconds, Timeout.Infinite);
            try
            {
                ProcessLifetime.KeepAlive();
                return action();
            }
            catch (Exception error)
            {
                return error.HResult < 0 ? error.HResult : Fail;
            }
        }
    }
}

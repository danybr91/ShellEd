using System.Runtime.InteropServices;

namespace ShellEd.ExplorerExtension
{
    /// <summary>
    /// Evita que, tras un fallo grave, Windows retenga este proceso mientras prepara su informe. Tarda varios segundos,
    /// el Explorador espera y la protección de <see cref="Watchdog"/> no puede actuar porque el proceso está detenido.
    /// </summary>
    internal static class ErrorReporting
    {
        private const uint NoFaultReport = 0x0002;

        [DllImport("kernel32.dll")]
        private static extern uint GetErrorMode();

        [DllImport("kernel32.dll")]
        private static extern uint SetErrorMode(uint mode);

        /// <summary>Los procesos que se abran desde este lo heredan, salvo que se pida lo contrario al crearlos.</summary>
        public static void Disable() => SetErrorMode(GetErrorMode() | NoFaultReport);

        public static bool IsDisabled => (GetErrorMode() & NoFaultReport) != 0;
    }
}

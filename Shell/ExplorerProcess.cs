using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace ShellEd
{
    internal static class ExplorerProcess
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetShellWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);

        /// <summary>Identificador del Explorador que muestra el Escritorio, o 0 si no está disponible.</summary>
        internal static int GetShellProcessId()
        {
            GetWindowThreadProcessId(GetShellWindow(), out int processId);
            return processId;
        }

        /// <summary>Reinicia el Explorador de esta sesión de Windows y espera a que el Escritorio esté disponible.</summary>
        internal static async Task RestartAsync()
        {
            int session = Process.GetCurrentProcess().SessionId;
            foreach (Process process in Process.GetProcessesByName("explorer").Where(item => item.SessionId == session))
            {
                using (process)
                {
                    process.Kill();
                    await process.WaitForExitAsync();
                }
            }

            // Windows suele volver a abrirlo; solo se inicia aquí si no lo hace.
            for (int attempt = 0; attempt < 20; attempt++)
            {
                await Task.Delay(250);
                if (Process.GetProcessesByName("explorer").Any(item => item.SessionId == session))
                {
                    await WaitForDesktopAsync();
                    return;
                }
            }
            Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
            await WaitForDesktopAsync();
        }

        private static async Task WaitForDesktopAsync()
        {
            for (int attempt = 0; GetShellWindow() == IntPtr.Zero && attempt < 60; attempt++) await Task.Delay(250);
            // La ventana existe un instante antes de que el Escritorio responda.
            await Task.Delay(1500);
        }
    }
}

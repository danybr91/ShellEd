using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace ShellEd
{
    /// <summary>
    /// Abre una página de «Configuración» de Windows. A veces Windows muestra su ventana pero deja el proceso suspendido,
    /// y entonces no responde ni al abrir otra página. En ese caso se cierra y se abre de nuevo.
    /// </summary>
    internal static class WindowsSettings
    {
        private const string FrameClass = "ApplicationFrameWindow";
        private const string ContentClass = "Windows.UI.Core.CoreWindow";

        private delegate bool WindowCallback(IntPtr window, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(WindowCallback callback, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr parent, WindowCallback callback, IntPtr parameter);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int length);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr window);

        /// <summary>Abre la página y devuelve si ha hecho falta cerrar antes una ventana que no respondía.</summary>
        public static async Task<bool> OpenAsync(string uri, string processName = "SystemSettings")
        {
            await Task.Run(() => Start(uri));
            // Suspendida durante varios segundos con la ventana a la vista: ya no va a responder.
            for (int check = 0; check < 5; check++)
            {
                await Task.Delay(600);
                if (!await Task.Run(() => FindFrozen(processName) != 0)) return false;
            }

            await Task.Run(() =>
            {
                using (Process process = Process.GetProcessById(FindFrozen(processName)))
                {
                    process.Kill();
                    process.WaitForExit(5000);
                }
                Start(uri);
            });
            return true;
        }

        private static void Start(string uri)
        {
            using Process process = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        }

        /// <summary>Proceso suspendido por completo cuya ventana está a la vista, o 0. Minimizada, lo normal es que se suspenda.</summary>
        internal static int FindFrozen(string processName)
        {
            foreach (Process process in Process.GetProcessesByName(processName))
            {
                using (process)
                {
                    try
                    {
                        if (process.Threads.Cast<ProcessThread>().All(IsSuspended) && HasShownWindow(process.Id)) return process.Id;
                    }
                    catch (InvalidOperationException)
                    {
                        // Se ha cerrado entre medias.
                    }
                }
            }
            return 0;
        }

        private static bool IsSuspended(ProcessThread thread)
        {
            return thread.ThreadState == ThreadState.Wait && thread.WaitReason == ThreadWaitReason.Suspended;
        }

        private static bool HasShownWindow(int processId)
        {
            bool found = false;
            EnumWindows((frame, _) =>
            {
                if (!HasClass(frame, FrameClass) || !IsWindowVisible(frame) || IsIconic(frame)) return true;
                EnumChildWindows(frame, (content, _) =>
                {
                    GetWindowThreadProcessId(content, out int owner);
                    found |= owner == processId && HasClass(content, ContentClass);
                    return !found;
                }, IntPtr.Zero);
                return !found;
            }, IntPtr.Zero);
            return found;
        }

        private static bool HasClass(IntPtr window, string name)
        {
            var text = new StringBuilder(64);
            GetClassName(window, text, text.Capacity);
            return text.ToString() == name;
        }
    }
}

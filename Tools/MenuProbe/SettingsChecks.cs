using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using static ShellEd.Probe.Program;

namespace ShellEd.Probe
{
    /// <summary>
    /// Apertura de «Configuración» cuando Windows la deja suspendida. Se imita con la Calculadora, que es del mismo tipo,
    /// para no cerrar la ventana de «Configuración» del usuario.
    /// </summary>
    internal static class SettingsChecks
    {
        private const string Name = "CalculatorApp";

        [DllImport("ntdll.dll")]
        private static extern int NtSuspendProcess(IntPtr process);

        public static void Run()
        {
            if (Process.GetProcessesByName(Name).Length > 0)
            {
                Console.WriteLine("     Omitida: la Calculadora ya está abierta.");
                return;
            }
            try
            {
                Check("Si responde, no se cierra", !Open() && Find() != null);
                using Process first = Find();
                Thread.Sleep(1500);
                Check("Con la ventana a la vista no se da por suspendida", WindowsSettings.FindFrozen(Name) == 0);
                NtSuspendProcess(first.Handle);
                Check("Se detecta suspendida con la ventana a la vista", WindowsSettings.FindFrozen(Name) == first.Id);
                bool reopened = Open();
                Thread.Sleep(2000);
                using Process second = Find();
                Check("Suspendida, se cierra y se abre otra que responde", reopened && first.HasExited && second != null
                    && second.Id != first.Id && WindowsSettings.FindFrozen(Name) == 0);
            }
            finally
            {
                foreach (Process process in Process.GetProcessesByName(Name)) process.Kill();
            }
        }

        private static bool Open()
        {
            Task<bool> opening = Task.Run(() => WindowsSettings.OpenAsync("calculator:", Name));
            return opening.Wait(TimeSpan.FromSeconds(40)) && opening.Result;
        }

        private static Process Find() => Process.GetProcessesByName(Name).FirstOrDefault();
    }
}

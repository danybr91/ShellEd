using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace ShellEd.Probe
{
    /// <summary>Comprueba ShellEd con un Registro y unas carpetas de prueba, sin tocar el menú real.</summary>
    internal static class Program
    {
        private static readonly Dictionary<string, Action> Groups = new(StringComparer.OrdinalIgnoreCase)
        {
            ["submenus"] = SubmenuChecks.Run,
            ["vacios"] = SubmenuChecks.RunEmpty,
            ["pendientes"] = PendingChecks.RunClassic,
            ["pendientes-moderno"] = PendingChecks.RunModern,
            ["flotantes"] = CascadeChecks.Run,
            ["copiar"] = CopyChecks.Run,
            ["ambito"] = ScopeChecks.Run,
            ["recuperar"] = RecoverChecks.Run,
            ["anadido"] = AddedChecks.Run,
            ["eliminar"] = DeleteChecks.Run,
            ["tema"] = ThemeChecks.Run,
            ["catalogo"] = CatalogChecks.Run,
            ["certificado"] = ModernPackageChecks.RunCertificate,
            ["reserva"] = ModernPackageChecks.RunReserve,
            ["rechazo"] = ModernPackageChecks.RunRejected,
            ["entradas"] = ModernServiceChecks.RunEntries,
            ["renovacion"] = ModernServiceChecks.RunRenewal,
            ["migracion"] = ModernServiceChecks.RunMigration,
            ["componente-antiguo"] = ModernServiceChecks.RunOldComponent,
            ["renovacion-pendiente"] = ModernServiceChecks.RunPendingRenewal,
            ["aviso-renovar"] = RenewalNoticeChecks.Run,
            ["editor"] = ModernEditorChecks.Run,
            ["vista"] = ModernPreviewChecks.Run,
            ["sitio"] = ModernPreviewChecks.RunPlacement,
            ["ajustes"] = SettingsChecks.Run,
            ["almacen"] = ModernServiceChecks.RunStorage
        };

        private static int failures;

        [STAThread]
        private static int Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            AppTheme.Initialize();
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            foreach (string name in args.Length > 0 ? args : Groups.Keys.ToArray())
            {
                Console.WriteLine($"== {name}");
                try
                {
                    Groups[name]();
                }
                catch (Exception error)
                {
                    Check("Sin errores inesperados: " + error, false);
                }
            }
            Console.WriteLine(failures == 0 ? "Todo correcto." : $"Fallos: {failures}.");
            return failures == 0 ? 0 : 1;
        }

        /// <summary>Atiende la ventana hasta que se cumple la condición o se agota el tiempo.</summary>
        internal static bool WaitFor(Func<bool> condition, int milliseconds)
        {
            var clock = Stopwatch.StartNew();
            while (!condition())
            {
                if (clock.ElapsedMilliseconds > milliseconds) return false;
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                Thread.Sleep(10);
            }
            return true;
        }

        internal static void Check(string name, bool passed)
        {
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")} {name}");
            if (!passed) failures++;
        }
    }
}
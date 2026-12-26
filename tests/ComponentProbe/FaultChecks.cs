using ShellEd.ExplorerExtension;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using static ShellEd.Probe.Program;

namespace ShellEd.Probe
{
    /// <summary>Qué recibe quien llama, y cuánto espera, cuando el componente falla de verdad.</summary>
    internal static class FaultChecks
    {
        private static readonly Guid Faulty = new("5c1de7b2-9a64-4f0e-8d37-0000000fa170");
        private static readonly Guid Stuck = new("5c1de7b2-9a64-4f0e-8d37-0000000fa171");

        // En qué debe acabar cada fallo: con el proceso vivo o cerrado.
        private static readonly (string Fault, bool Survives)[] Faults =
        {
            ("excepcion", true), ("excepcion en otro hilo", false), ("memoria no valida", false), ("desbordamiento de pila", false),
            ("cierre brusco", false), ("bloqueo de 30 s", false), ("bucle sin fin", false)
        };

        public static void Run()
        {
            using var host = new ComHost("FaultFolder", "ComponentFaults.comhost.dll", new[] { Faulty, Stuck });
            Exception failure = null;
            // Un hilo STA, como el de las ventanas del Explorador.
            var thread = new Thread(() =>
            {
                try
                {
                    CheckFaults(host);
                    CheckBackground(host);
                    CheckActivation();
                }
                catch (Exception error)
                {
                    failure = error;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            Check("Sin errores inesperados " + failure, failure == null);
        }

        private static void CheckFaults(ComHost host)
        {
            var calls = new (string Name, Func<IExplorerCommand, int> Run)[]
            {
                ("título", command => command.GetTitle(IntPtr.Zero, out _)),
                ("estado", command => command.GetState(IntPtr.Zero, 0, out int state) is int code && code == 0 && state == 2 ? 1 : code),
                ("ejecución", command => command.Invoke(IntPtr.Zero, IntPtr.Zero))
            };
            foreach (var (fault, survives) in Faults)
            {
                foreach (var (name, run) in calls)
                {
                    SetFault(host, "ninguno");
                    Marshal.ThrowExceptionForHR(ComHost.TryCreate(Faulty, out IExplorerCommand command));
                    command.GetTitle(IntPtr.Zero, out _);
                    SetFault(host, fault);
                    var clock = Stopwatch.StartNew();
                    int code = run(command);
                    long time = clock.ElapsedMilliseconds;

                    // Las demás llamadas de la misma apertura del menú no deben volver a esperar.
                    clock.Restart();
                    if (!survives) command.GetFlags(out _);
                    long next = clock.ElapsedMilliseconds;
                    bool alive = host.Hosts().Count > 0;
                    SetFault(host, "ninguno");
                    clock.Restart();
                    bool recovered = ComHost.TryCreate(Faulty, out IExplorerCommand other) == 0 && other.GetTitle(IntPtr.Zero, out _) == 0;
                    Check($"{fault}, {name}: {(code == 1 ? "oculta" : $"0x{code:X8}")} en {time} ms; siguiente llamada {next} ms; se recupera en {clock.ElapsedMilliseconds} ms",
                        code != 0 && time < Watchdog.LimitMilliseconds + 1000 && next < 200 && alive == survives && recovered);
                    // Si Windows preparase su informe, tardaría más de un segundo.
                    if (fault is "memoria no valida" or "desbordamiento de pila") Check($"{fault}, {name}: Windows no retiene el proceso", time < 1000);
                    // Soltar un objeto de un proceso cerrado tampoco debe esperar.
                    clock.Restart();
                    Marshal.FinalReleaseComObject(command);
                    if (clock.ElapsedMilliseconds > 200) Check($"Soltar la entrada tarda {clock.ElapsedMilliseconds} ms", false);
                }
            }
        }

        /// <summary>El programa de una entrada se abre en segundo plano: el proceso no debe cerrarse antes de terminar.</summary>
        private static void CheckBackground(ComHost host)
        {
            host.Kill();
            SetFault(host, "ninguno");
            Marshal.ThrowExceptionForHR(ComHost.TryCreate(Faulty, out IExplorerCommand command));
            command.GetTitle(IntPtr.Zero, out _);
            var clock = Stopwatch.StartNew();
            Marshal.FinalReleaseComObject(command);
            while (host.Hosts().Count > 0 && clock.ElapsedMilliseconds < 20000) Thread.Sleep(50);
            // En las pruebas el plazo es de 4 s, a los que Windows añade los suyos.
            Check($"Sin uso, el proceso se conserva y después se cierra: {clock.Elapsed.TotalSeconds:F1} s",
                clock.Elapsed.TotalSeconds is > 6 and < 15);

            SetFault(host, "tarea en segundo plano");
            Marshal.ThrowExceptionForHR(ComHost.TryCreate(Faulty, out command));
            command.GetTitle(IntPtr.Zero, out _);
            Marshal.FinalReleaseComObject(command);
            Thread.Sleep(14500);
            Check("Un programa que tarda en abrirse no se queda a medias", File.Exists(Path.Combine(host.Data, "terminada.txt")));
            for (clock.Restart(); host.Hosts().Count > 0 && clock.ElapsedMilliseconds < 12000;) Thread.Sleep(50);
            Check($"Después el proceso se cierra ({clock.Elapsed.TotalSeconds:F1} s)", host.Hosts().Count == 0);
        }

        private static void CheckActivation()
        {
            var clock = Stopwatch.StartNew();
            int code = ComHost.TryCreate(Stuck, out _);
            Console.WriteLine($"     Bloqueo de 30 s al crear la entrada: 0x{code:X8} en {clock.ElapsedMilliseconds} ms (aquí no actúa la protección)");
        }

        private static void SetFault(ComHost host, string fault) => File.WriteAllText(Path.Combine(host.Data, "fallo.txt"), fault);
    }
}

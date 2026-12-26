using Microsoft.Win32;
using ShellEd.ExplorerExtension;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Threading;

namespace ShellEd.Probe
{
    /// <summary>Tiempos de la primera apertura y de las siguientes, según el número de entradas.</summary>
    internal static class TimeChecks
    {
        private const int Rounds = 7;
        private static readonly Guid Unknown = new("00000000-0000-0000-c000-000000000046");

        [DllImport("ole32.dll")]
        private static extern int CoCreateInstance(in Guid classId, IntPtr outer, int context, in Guid id, out IntPtr result);

        /// <summary>Compara la primera apertura con distintos ajustes de .NET: «nombre=valor,nombre=valor» en cada argumento.</summary>
        public static void CompareSettings(IEnumerable<string> variants)
        {
            var thread = new Thread(() =>
            {
                var hosts = variants.Prepend(string.Empty).Select(variant => (Name: variant, Host: Create(1, false), Times: new List<double>())).ToList();
                foreach (var (name, host, _) in hosts)
                {
                    string path = Path.Combine(host.Component, "ShellEd.ExplorerExtension.runtimeconfig.json");
                    var json = JsonNode.Parse(File.ReadAllText(path));
                    var settings = json["runtimeOptions"]["configProperties"] ??= new JsonObject();
                    foreach (string[] setting in name.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(text => text.Split('=')))
                    {
                        settings[setting[0]] = bool.Parse(setting[1]);
                    }
                    File.WriteAllText(path, json.ToJsonString());
                }
                // Todas las copias usan la misma clase: solo cuenta la registrada en último lugar, así que se vuelve a registrar.
                for (int round = 0; round < 15; round++)
                {
                    foreach (var (_, host, times) in hosts)
                    {
                        host.Register();
                        times.Add(Open(1));
                        host.Kill();
                    }
                }
                foreach (var (name, host, times) in hosts)
                {
                    Console.WriteLine($"     {(name.Length == 0 ? "sin cambios" : name)}: {Describe(times)}");
                    host.Dispose();
                }
            });
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
            thread.Join();
        }

        public static void Run()
        {
            var thread = new Thread(() =>
            {
                MeasureNative();
                foreach (bool shared in new[] { false, true })
                {
                    using var host = Create(20, shared);
                    if (!shared) MeasureSteps(host);
                    foreach (int count in new[] { 1, 5, 10, 20 }) MeasureEntries(host, count, shared);
                }
            });
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
            thread.Join();
        }

        private static int GetSlot(int index) => ModernMenuSlots.Maximum - index;

        private static ComHost Create(int count, bool shared)
        {
            var slots = Enumerable.Range(0, count).Select(GetSlot).ToList();
            var host = new ComHost("ComponentFolder", "ShellEd.ExplorerExtension.comhost.dll", slots.Select(ModernMenuSlots.GetClassId), shared);
            string json = new ModernMenuNode { Title = "Entrada", Icon = @"%SystemRoot%\System32\shell32.dll,-16" }.ToJson();
            foreach (int slot in slots) File.WriteAllText(Path.Combine(host.Data, ModernMenuSlots.GetDataFileName(slot)), json);
            return host;
        }

        /// <summary>
        /// Referencia para C++: un dllhost nuevo que carga una biblioteca de Windows. La clase no existe en ella, así que
        /// contesta con un error, pero ya ha hecho lo que cuesta: iniciar el proceso y cargar la biblioteca.
        /// </summary>
        private static void MeasureNative()
        {
            const string classes = @"Software\Classes\";
            var ids = Enumerable.Range(0, 20).Select(_ => Guid.NewGuid()).ToList();
            try
            {
                foreach (string id in ids.Select(id => id.ToString("B")))
                {
                    using (var application = Registry.CurrentUser.CreateSubKey(classes + @"AppID\" + id)) application.SetValue("DllSurrogate", "");
                    using var type = Registry.CurrentUser.CreateSubKey(classes + @"CLSID\" + id);
                    type.SetValue("AppID", id);
                    using var server = type.CreateSubKey("InprocServer32");
                    server.SetValue("", Path.Combine(Environment.SystemDirectory, "propsys.dll"));
                    server.SetValue("ThreadingModel", "Apartment");
                }
                var times = new List<double>();
                var codes = new HashSet<int>();
                foreach (Guid id in ids)
                {
                    var clock = Stopwatch.StartNew();
                    codes.Add(CoCreateInstance(id, IntPtr.Zero, 4, Unknown, out _));
                    times.Add(clock.Elapsed.TotalMilliseconds);
                }
                Console.WriteLine($"     Proceso nuevo con una biblioteca nativa: {Describe(times)}; "
                    + $"respuesta {string.Join(", ", codes.Select(code => $"0x{code:X8}"))}");
            }
            finally
            {
                foreach (string id in ids.Select(id => id.ToString("B")))
                {
                    Registry.CurrentUser.DeleteSubKeyTree(classes + @"CLSID\" + id, false);
                    Registry.CurrentUser.DeleteSubKeyTree(classes + @"AppID\" + id, false);
                }
            }
        }

        private static void MeasureSteps(ComHost host)
        {
            var steps = new Dictionary<string, List<double>>();
            for (int round = 0; round < Rounds; round++)
            {
                host.Kill();
                var clock = Stopwatch.StartNew();
                void Step(string name)
                {
                    if (!steps.TryGetValue(name, out var list)) steps[name] = list = new List<double>();
                    list.Add(clock.Elapsed.TotalMilliseconds);
                    clock.Restart();
                }
                ComHost.TryCreate(ModernMenuSlots.GetClassId(GetSlot(0)), out IExplorerCommand command);
                Step("crear (proceso y .NET)");
                command.GetState(IntPtr.Zero, 0, out _);
                Step("estado (primera lectura)");
                command.GetTitle(IntPtr.Zero, out _);
                Step("título");
                command.GetIcon(IntPtr.Zero, out _);
                Step("icono");
                command.GetFlags(out _);
                Step("tipo");
                Marshal.FinalReleaseComObject(command);
            }
            foreach (var (name, times) in steps) Console.WriteLine($"     {name}: {Describe(times)}");
        }

        private static void MeasureEntries(ComHost host, int count, bool shared)
        {
            var cold = new List<double>();
            var warm = new List<double>();
            var parallel = new List<double>();
            for (int round = 0; round < Rounds - 2; round++)
            {
                host.Kill();
                cold.Add(Open(count));
                for (int repeat = 0; repeat < 3; repeat++) warm.Add(Open(count));
                host.Kill();
                var clock = Stopwatch.StartNew();
                var threads = Enumerable.Range(0, count).Select(index => new Thread(() => Query(index))).ToList();
                threads.ForEach(thread => thread.Start());
                threads.ForEach(thread => thread.Join());
                parallel.Add(clock.Elapsed.TotalMilliseconds);
            }
            Console.WriteLine($"     {count} entradas, {(shared ? "un proceso" : "un proceso cada una")}: "
                + $"en frío {Describe(cold)}, a la vez {Describe(parallel)}, en caliente {Describe(warm)}");
        }

        private static double Open(int count)
        {
            var clock = Stopwatch.StartNew();
            for (int index = 0; index < count; index++) Query(index);
            return clock.Elapsed.TotalMilliseconds;
        }

        private static void Query(int index)
        {
            Marshal.ThrowExceptionForHR(ComHost.TryCreate(ModernMenuSlots.GetClassId(GetSlot(index)), out IExplorerCommand command));
            command.GetState(IntPtr.Zero, 0, out _);
            command.GetTitle(IntPtr.Zero, out _);
            command.GetIcon(IntPtr.Zero, out _);
            command.GetFlags(out _);
            Marshal.FinalReleaseComObject(command);
        }

        private static string Describe(List<double> times)
        {
            return times.Count == 0 ? "sin datos" : $"{times.Order().ElementAt(times.Count / 2):F0} ms ({times.Min():F0}-{times.Max():F0})";
        }
    }
}

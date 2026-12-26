using Microsoft.Win32;
using ShellEd.ExplorerExtension;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using static ShellEd.Probe.Program;

namespace ShellEd.Probe
{
    /// <summary>
    /// Activa el componente en un dllhost propio, registrado solo para este usuario con los últimos huecos, y lo borra al
    /// terminar. Ningún menú de Windows usa ese registro.
    /// </summary>
    internal static class ComChecks
    {
        private const string Classes = @"Software\Classes\";
        private const int LocalServer = 4;
        private const int Entries = 10;
        private const int LastSlot = ModernMenuSlots.Maximum;
        private static readonly int[] Slots = Enumerable.Range(LastSlot - Entries + 1, Entries).ToArray();
        private static readonly Guid CommandId = new("a08ce4d0-fa25-44ab-b57c-c7b1c323e0b9");
        private static string root;

        [DllImport("ole32.dll")]
        private static extern int CoCreateInstance(in Guid classId, IntPtr outer, int context, in Guid id, out IntPtr result);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void SHCreateItemFromParsingName(string path, IntPtr context, in Guid id, out IntPtr item);

        [DllImport("shell32.dll", PreserveSig = false)]
        private static extern void SHCreateShellItemArrayFromShellItem(IntPtr item, in Guid id, out IntPtr array);

        [ComImport, Guid("6d5140c1-7436-11ce-8034-00aa006009fa"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IServiceProvider
        {
            [PreserveSig] int QueryService(in Guid service, in Guid id, out IntPtr result);
        }

        /// <summary>Imita un Explorador que no contesta.</summary>
        [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
        public sealed class StuckSite : IServiceProvider
        {
            public readonly ManualResetEventSlim Release = new();

            public int QueryService(in Guid service, in Guid id, out IntPtr result)
            {
                result = IntPtr.Zero;
                Release.Wait(TimeSpan.FromSeconds(60));
                return unchecked((int)0x80004002);
            }
        }

        public static void Run()
        {
            root = Directory.CreateTempSubdirectory("ShellEdProbe").FullName;
            try
            {
                string source = typeof(ComChecks).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                    .Single(item => item.Key == "ComponentFolder").Value;
                string component = Directory.CreateDirectory(Path.Combine(root, "componente")).FullName;
                Directory.CreateDirectory(Path.Combine(root, "data"));
                foreach (string file in Directory.GetFiles(source))
                {
                    File.Copy(file, Path.Combine(component, Path.GetFileName(file)));
                }
                WriteNode("Primera");
                foreach (string id in Slots.Select(slot => ModernMenuSlots.GetClassId(slot).ToString("B")))
                {
                    using var application = Registry.CurrentUser.CreateSubKey(Classes + @"AppID\" + id);
                    application.SetValue("DllSurrogate", "");
                    using var type = Registry.CurrentUser.CreateSubKey(Classes + @"CLSID\" + id);
                    type.SetValue("AppID", id);
                    using var server = type.CreateSubKey("InprocServer32");
                    server.SetValue("", Path.Combine(component, "ShellEd.ExplorerExtension.comhost.dll"));
                    server.SetValue("ThreadingModel", "Apartment");
                }

                Exception failure = null;
                var thread = new Thread(() =>
                {
                    try
                    {
                        CheckComponent();
                    }
                    catch (Exception error)
                    {
                        failure = error;
                    }
                });
                thread.SetApartmentState(ApartmentState.MTA);
                thread.Start();
                thread.Join();
                Check("Sin errores inesperados " + failure, failure == null);
            }
            finally
            {
                KillHosts();
                foreach (string id in Slots.Select(slot => ModernMenuSlots.GetClassId(slot).ToString("B")))
                {
                    Registry.CurrentUser.DeleteSubKeyTree(Classes + @"CLSID\" + id, false);
                    Registry.CurrentUser.DeleteSubKeyTree(Classes + @"AppID\" + id, false);
                }
                for (int attempt = 0; attempt < 20 && Directory.Exists(root); attempt++)
                {
                    try
                    {
                        Directory.Delete(root, true);
                    }
                    catch (Exception)
                    {
                        Thread.Sleep(100);
                    }
                }
            }
        }

        private static void CheckComponent()
        {
            var cold = new List<double>();
            var warm = new List<double>();
            for (int round = 0; round < 5; round++)
            {
                KillHosts();
                cold.Add(Measure());
                for (int repeat = 0; repeat < 10; repeat++) warm.Add(Measure());
            }
            Console.WriteLine($"     En frío: {string.Join(", ", cold.Select(time => time.ToString("F0")))} ms");
            Console.WriteLine($"     En caliente: mediana {warm.OrderBy(time => time).ElementAt(warm.Count / 2):F1} ms, máximo {warm.Max():F1} ms");
            Check("Se activa fuera de este programa", Hosts().Count == 1);
            MeasureSeveral();

            var command = Create();
            Check("Lee el título y el icono", Title(command) == "Primera"
                && Icon(command).Equals(Environment.SystemDirectory + @"\shell32.dll,-16", StringComparison.OrdinalIgnoreCase));
            WriteNode("Segunda", new ModernMenuNode { Title = "Hija uno" }, new ModernMenuNode { Title = "Hija dos" });
            command.GetFlags(out int flags);
            Check("Un cambio del archivo se ve sin reiniciar nada", Title(command) == "Segunda" && flags == 1);
            Check("Enumera el submenú", Children(command).Select(Title).SequenceEqual(new[] { "Hija uno", "Hija dos" }));

            string file = Path.Combine(root, "data", ModernMenuSlots.GetDataFileName(LastSlot));
            File.WriteAllText(file, "{ roto");
            int code = command.GetTitle(IntPtr.Zero, out _);
            command.GetState(IntPtr.Zero, 0, out int state);
            Check("Con el archivo dañado devuelve un error y se oculta, sin caerse", code < 0 && state == 2 && Hosts().Count == 1);

            string target = Path.Combine(root, "un archivo & más.txt");
            File.WriteAllText(target, string.Empty);
            WriteNode("Menú", new ModernMenuNode { Title = "Abrir", Executable = $"\"{Environment.ProcessPath}\"", Parameters = $"--anotar \"{root}\\r\" \"%1\"" });
            IntPtr items = CreateItems(target);
            int invoked = Children(command).Single().Invoke(items, IntPtr.Zero);
            var results = LogicChecks.ReadResults(root, 1);
            Check("Al pulsar una hija se abre el programa con el archivo", invoked == 0 && results.Count == 1 && results[0][0] == target);
            Check("Los fallos de ese programa se siguen informando a Windows", results.Count == 1 && results[0][2] == "informes=True");
            WriteNode("Primera");
            command.GetState(items, 0, out state);
            Check(MenuVisibility.IsClassicForced() ? "Con el menú clásico activo queda oculta" : "Con el menú moderno activo se muestra",
                state == (MenuVisibility.IsClassicForced() ? 2 : 0));

            CheckHang(command);
            CheckCrash();
        }

        private static void CheckHang(IExplorerCommand command)
        {
            var site = new StuckSite();
            IntPtr pointer = Marshal.GetIUnknownForObject(site);
            var clock = Stopwatch.StartNew();
            int code = ((IObjectWithSite)command).SetSite(pointer);
            Console.WriteLine($"     Bloqueado: quien llama recupera el control en {clock.ElapsedMilliseconds} ms (0x{code:X8})");
            Check("Un bloqueo se corta solo y devuelve un error", code < 0 && clock.ElapsedMilliseconds < Watchdog.LimitMilliseconds + 2000);
            site.Release.Set();
            Marshal.Release(pointer);
            Check("Tras el bloqueo, la siguiente apertura funciona", Title(Create()) == "Primera");
        }

        private static void CheckCrash()
        {
            var command = Create();
            var site = new StuckSite();
            IntPtr pointer = Marshal.GetIUnknownForObject(site);
            var killer = new Timer(_ => KillHosts(), null, 500, Timeout.Infinite);
            var clock = Stopwatch.StartNew();
            int code = ((IObjectWithSite)command).SetSite(pointer);
            Console.WriteLine($"     Caída a mitad de una llamada: devuelve 0x{code:X8} a los {clock.ElapsedMilliseconds} ms");
            Check("Una caída devuelve un error a quien llama, que sigue funcionando", code < 0 && clock.ElapsedMilliseconds < 2500);
            killer.Dispose();
            site.Release.Set();
            Marshal.Release(pointer);
            Check("Un objeto de un proceso caído da error, sin arrastrar a quien llama", command.GetFlags(out _) < 0);
            clock.Restart();
            Check("Tras la caída, la siguiente apertura funciona", Title(Create()) == "Primera");
            Console.WriteLine($"     Recuperación: {clock.ElapsedMilliseconds} ms");
        }

        /// <summary>Cada entrada tiene su propio proceso, así que el coste crece con el número de entradas.</summary>
        private static void MeasureSeveral()
        {
            string data = Path.Combine(root, "data");
            foreach (int slot in Slots.SkipLast(1))
            {
                File.Copy(Path.Combine(data, ModernMenuSlots.GetDataFileName(LastSlot)), Path.Combine(data, ModernMenuSlots.GetDataFileName(slot)));
            }
            KillHosts();
            var clock = Stopwatch.StartNew();
            foreach (int slot in Slots) Measure(slot);
            double cold = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            foreach (int slot in Slots) Measure(slot);
            var hosts = Hosts();
            Console.WriteLine($"     {Entries} entradas seguidas: en frío {cold:F0} ms, en caliente {clock.Elapsed.TotalMilliseconds:F0} ms;"
                + $" {hosts.Count} procesos, {hosts.Sum(host => host.PrivateMemorySize64) / 1048576.0 / hosts.Count:F0} MB cada uno");
            KillHosts();
        }

        /// <summary>Hace lo mismo que el menú al abrirse: activar, y pedir estado, título, icono y tipo.</summary>
        private static double Measure(int slot = LastSlot)
        {
            var clock = Stopwatch.StartNew();
            var command = Create(slot);
            command.GetState(IntPtr.Zero, 0, out _);
            Title(command);
            Icon(command);
            command.GetFlags(out _);
            double time = clock.Elapsed.TotalMilliseconds;
            Marshal.FinalReleaseComObject(command);
            return time;
        }

        private static IExplorerCommand Create(int slot = LastSlot)
        {
            Marshal.ThrowExceptionForHR(CoCreateInstance(ModernMenuSlots.GetClassId(slot), IntPtr.Zero, LocalServer, CommandId, out IntPtr pointer));
            var command = (IExplorerCommand)Marshal.GetUniqueObjectForIUnknown(pointer);
            Marshal.Release(pointer);
            return command;
        }

        private static string Title(IExplorerCommand command)
        {
            Marshal.ThrowExceptionForHR(command.GetTitle(IntPtr.Zero, out IntPtr text));
            return TakeText(text);
        }

        private static string Icon(IExplorerCommand command)
        {
            Marshal.ThrowExceptionForHR(command.GetIcon(IntPtr.Zero, out IntPtr text));
            return TakeText(text);
        }

        private static string TakeText(IntPtr text)
        {
            string value = Marshal.PtrToStringUni(text);
            Marshal.FreeCoTaskMem(text);
            return value;
        }

        private static List<IExplorerCommand> Children(IExplorerCommand command)
        {
            Marshal.ThrowExceptionForHR(command.EnumSubCommands(out IntPtr pointer));
            var children = (IEnumExplorerCommand)Marshal.GetUniqueObjectForIUnknown(pointer);
            Marshal.Release(pointer);
            var result = new List<IExplorerCommand>();
            IntPtr buffer = Marshal.AllocCoTaskMem(IntPtr.Size * 2);
            while (children.Next(1, buffer, buffer + IntPtr.Size) == 0)
            {
                IntPtr child = Marshal.ReadIntPtr(buffer);
                result.Add((IExplorerCommand)Marshal.GetUniqueObjectForIUnknown(child));
                Marshal.Release(child);
            }
            Marshal.FreeCoTaskMem(buffer);
            return result;
        }

        private static IntPtr CreateItems(string path)
        {
            SHCreateItemFromParsingName(path, IntPtr.Zero, new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), out IntPtr item);
            SHCreateShellItemArrayFromShellItem(item, new Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), out IntPtr array);
            Marshal.Release(item);
            return array;
        }

        private static void WriteNode(string title, params ModernMenuNode[] children)
        {
            var node = new ModernMenuNode { Title = title, Icon = @"%SystemRoot%\System32\shell32.dll,-16", Children = children.Length == 0 ? null : children.ToList() };
            File.WriteAllText(Path.Combine(root, "data", ModernMenuSlots.GetDataFileName(LastSlot)), node.ToJson());
        }

        /// <summary>Los dllhost que tienen cargada la copia de prueba del componente; ningún otro.</summary>
        private static List<Process> Hosts() => Process.GetProcessesByName("dllhost").Where(process =>
        {
            try
            {
                return process.Modules.Cast<ProcessModule>().Any(module => module.FileName.StartsWith(root, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception)
            {
                return false;
            }
        }).ToList();

        private static void KillHosts()
        {
            foreach (var host in Hosts())
            {
                host.Kill();
                host.WaitForExit(5000);
            }
        }
    }
}

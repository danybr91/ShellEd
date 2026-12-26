using ShellEd.ExplorerExtension;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using static ShellEd.Probe.Program;

namespace ShellEd.Probe
{
    /// <summary>Dónde aparece cada entrada y cómo se pasan los argumentos.</summary>
    internal static class LogicChecks
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CommandLineToArgvW(string line, out int count);

        public static void Run()
        {
            CheckSlots();
            CheckPlaces();
            CheckArguments();
            CheckLaunch();
        }

        private static void CheckSlots()
        {
            var types = typeof(SlotCommand).Assembly.GetTypes().Where(type => type.IsSubclassOf(typeof(SlotCommand))).ToList();
            var slots = types.Select(type => ModernMenuSlots.GetSlot(type.GUID)).OrderBy(slot => slot);
            Check("Hay una clase para cada hueco", slots.SequenceEqual(Enumerable.Range(1, ModernMenuSlots.Maximum)));
            Check("Un identificador ajeno no es un hueco", ModernMenuSlots.GetSlot(Guid.NewGuid()) == 0
                && ModernMenuSlots.GetSlot(ModernMenuSlots.GetClassId(ModernMenuSlots.Maximum + 1)) == 0);
        }

        private static void CheckPlaces()
        {
            var window = new MenuSite { Folder = @"C:\Carpeta" };
            var desktop = new MenuSite { Folder = @"C:\Escritorio", IsDesktop = true };
            (string, bool) file = (@"C:\Carpeta\a.txt", false), folder = (@"C:\Carpeta\b", true);
            string Find(MenuSite site, params (string, bool)[] items) => MenuVisibility.FindPlace(items, site);
            Check("Reconoce archivos, carpetas y mezclas", Find(window, file) == "file" && Find(window, folder) == "folder"
                && Find(window, file, folder) == "mixed");
            Check("Reconoce el fondo, también si Windows indica la carpeta abierta", Find(window) == "background"
                && Find(window, (@"C:\Carpeta\", true)) == "background");
            Check("Reconoce el Escritorio", Find(desktop) == "desktop" && Find(desktop, (@"C:\Escritorio", true)) == "desktop"
                && Find(desktop, file) == "file");

            bool Shows(string[] places, string[] extensions, string place, params string[] files) => MenuVisibility.Matches(
                new ModernMenuNode { Places = places.ToList(), Extensions = extensions?.ToList() }, place, files);
            foreach (string place in new[] { "file", "folder", "background", "desktop" })
            {
                Check($"La entrada de «{place}» solo sale en su sitio", new[] { "file", "folder", "background", "desktop", "mixed" }
                    .All(other => Shows(new[] { place }, null, other) == (other == place)));
            }
            var emptyMenu = new ModernMenuNode { Title = "Vacío", Children = new List<ModernMenuNode>() };
            Check("Un menú vacío no sale", !MenuVisibility.IsVisible(emptyMenu, IntPtr.Zero, null));
            Check("Una mezcla exige admitir archivos y carpetas", Shows(new[] { "file", "folder" }, null, "mixed"));
            Check("La extensión se respeta sin distinguir mayúsculas", Shows(new[] { "file" }, new[] { ".txt" }, "file", "a.TXT")
                && !Shows(new[] { "file" }, new[] { ".txt" }, "file", "a.txt", "b.png"));
        }

        private static void CheckArguments()
        {
            string[] paths = { @"C:\a.txt", @"C:\con espacios\a b.txt", @"C:\", @"D:\x & calc\100% (1)^.txt", @"\\servidor\carpeta\" };
            foreach (var (parameters, before, after) in new[]
            {
                ("\"%1\"", new string[0], new string[0]), ("%v", new string[0], new string[0]),
                ("/a \"%V\" /b", new[] { "/a" }, new[] { "/b" }), ("/a %1 \"dos palabras\"", new[] { "/a" }, new[] { "dos palabras" }),
                ("\"di \\\"hola\\\"\" %1", new[] { "di \"hola\"" }, new string[0])
            })
            {
                Check($"Cada ruta es un solo argumento: {parameters}", paths.All(path =>
                    Split(CommandArguments.Replace(parameters, path)).SequenceEqual(before.Append(path).Concat(after))));
            }
            Check("La ruta puede ir pegada a una opción", Split(CommandArguments.Replace("/select,\"%1\"", paths[1])).Single() == "/select," + paths[1]);
            Check("Los parámetros sin ruta no cambian", !CommandArguments.UsesPath("/x \"100%\"") && CommandArguments.Replace("/x \"y\"", "z") == "/x \"y\"");
            Check("Se rechazan los archivos por lotes", CommandArguments.IsBatchFile("\"C:\\a b\\c.BAT\"") && CommandArguments.IsBatchFile("c.cmd. ")
                && !CommandArguments.IsBatchFile(@"C:\bat\c.exe"));
        }

        private static void CheckLaunch()
        {
            string folder = Directory.CreateTempSubdirectory("ShellEdProbe").FullName;
            try
            {
                var files = new[] { "a & calc.txt", "b%TEMP%.txt" }.Select(name => Path.Combine(folder, name)).ToList();
                files.ForEach(file => File.WriteAllText(file, string.Empty));
                CommandLauncher.Launch(new ModernMenuNode
                {
                    Title = "Prueba", Executable = "\"" + Environment.ProcessPath + "\"", Parameters = $"--anotar \"{folder}\\r\" %1"
                }, files);
                var results = ReadResults(folder, 2);
                Check("Se abre el programa una vez por archivo, con su ruta exacta", results.Count == 2
                    && files.All(file => results.Any(arguments => arguments[0] == file)));
                Check("El programa empieza en la carpeta del archivo", results.All(arguments => arguments[1] == "cwd=" + folder));
                Check("Un programa que no existe da el error de Windows", GetLaunchError(Path.Combine(folder, "no existe.exe")) == 2);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        private static int GetLaunchError(string executable)
        {
            try
            {
                CommandLauncher.Launch(new ModernMenuNode { Executable = executable }, Array.Empty<string>());
                return 0;
            }
            catch (Win32Exception error)
            {
                return error.NativeErrorCode;
            }
        }

        internal static List<string[]> ReadResults(string folder, int count)
        {
            for (int attempt = 0; attempt < 100 && Directory.GetFiles(folder, "r.*.json").Length < count; attempt++) Thread.Sleep(100);
            Thread.Sleep(300);
            return Directory.GetFiles(folder, "r.*.json").Select(file => JsonSerializer.Deserialize<string[]>(File.ReadAllText(file))).ToList();
        }

        private static string[] Split(string arguments)
        {
            IntPtr list = CommandLineToArgvW("x.exe " + arguments, out int count);
            return Enumerable.Range(1, count - 1).Select(index => Marshal.PtrToStringUni(Marshal.ReadIntPtr(list, index * IntPtr.Size))).ToArray();
        }
    }
}

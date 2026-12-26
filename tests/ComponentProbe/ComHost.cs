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

namespace ShellEd.Probe
{
    /// <summary>
    /// Copia de prueba de un componente, registrada solo para este usuario con identificadores que ningún menú usa. Se
    /// activa en un dllhost propio, y al terminar se borra todo.
    /// </summary>
    internal sealed class ComHost : IDisposable
    {
        private const string Classes = @"Software\Classes\";
        private const int LocalServer = 4;
        private static readonly Guid CommandId = new("a08ce4d0-fa25-44ab-b57c-c7b1c323e0b9");
        private readonly List<string> ids;
        private readonly string library;
        private readonly bool shared;

        [DllImport("ole32.dll")]
        private static extern int CoCreateInstance(in Guid classId, IntPtr outer, int context, in Guid id, out IntPtr result);

        /// <param name="folderKey">Carpeta del componente, según los metadatos del proyecto.</param>
        /// <param name="shared">Todas las clases en un solo proceso, en vez de uno por clase.</param>
        public ComHost(string folderKey, string library, IEnumerable<Guid> classes, bool shared = false)
        {
            ids = classes.Select(id => id.ToString("B")).ToList();
            Root = Directory.CreateTempSubdirectory("ShellEdProbe").FullName;
            Component = Directory.CreateDirectory(Path.Combine(Root, "componente")).FullName;
            Data = Directory.CreateDirectory(Path.Combine(Root, "data")).FullName;
            string source = typeof(ComHost).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(item => item.Key == folderKey).Value;
            foreach (string file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(Component, Path.GetFileName(file)));
            this.library = library;
            this.shared = shared;
            Register();
        }

        public void Register()
        {
            foreach (string id in ids)
            {
                string application = shared ? ids[0] : id;
                using (var key = Registry.CurrentUser.CreateSubKey(Classes + @"AppID\" + application)) key.SetValue("DllSurrogate", "");
                using var type = Registry.CurrentUser.CreateSubKey(Classes + @"CLSID\" + id);
                type.SetValue("AppID", application);
                using var server = type.CreateSubKey("InprocServer32");
                server.SetValue("", Path.Combine(Component, library));
                server.SetValue("ThreadingModel", "Apartment");
            }
        }

        public string Root { get; }
        public string Component { get; }
        public string Data { get; }

        public static int TryCreate(Guid classId, out IExplorerCommand command)
        {
            command = null;
            int code = CoCreateInstance(classId, IntPtr.Zero, LocalServer, CommandId, out IntPtr pointer);
            if (code != 0) return code;
            command = (IExplorerCommand)Marshal.GetUniqueObjectForIUnknown(pointer);
            Marshal.Release(pointer);
            return code;
        }

        /// <summary>Los dllhost que tienen cargada esta copia; ningún otro.</summary>
        public List<Process> Hosts() => Process.GetProcessesByName("dllhost").Where(process =>
        {
            try
            {
                return process.Modules.Cast<ProcessModule>().Any(module => module.FileName.StartsWith(Root, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception)
            {
                return false;
            }
        }).ToList();

        public void Kill()
        {
            foreach (Process host in Hosts())
            {
                try
                {
                    host.Kill();
                }
                catch (InvalidOperationException)
                {
                    // Ya se había cerrado.
                }
                host.WaitForExit(5000);
            }
        }

        public void Dispose()
        {
            Kill();
            foreach (string id in ids)
            {
                Registry.CurrentUser.DeleteSubKeyTree(Classes + @"CLSID\" + id, false);
                Registry.CurrentUser.DeleteSubKeyTree(Classes + @"AppID\" + id, false);
            }
            for (int attempt = 0; attempt < 30 && Directory.Exists(Root); attempt++)
            {
                try
                {
                    Directory.Delete(Root, true);
                }
                catch (Exception)
                {
                    Thread.Sleep(100);
                }
            }
        }
    }
}

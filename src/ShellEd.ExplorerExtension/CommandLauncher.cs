using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace ShellEd.ExplorerExtension
{
    /// <summary>Abre el programa de una entrada directamente, sin pasar por el intérprete de comandos.</summary>
    internal static class CommandLauncher
    {
        private const int ElevationRequired = 740;
        private const int CancelledByUser = 1223;
        private const uint MessageError = 0x10;
        private const uint MessageForeground = 0x10000;
        private const uint DefaultErrorMode = 0x04000000;

        [StructLayout(LayoutKind.Sequential)]
        private struct StartupInfo
        {
            public int Size;
            public IntPtr Reserved, Desktop, Title;
            public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
            public short ShowWindow, ReservedSize;
            public IntPtr ReservedData, Input, Output, Error;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessInformation
        {
            public IntPtr Process, Thread;
            public int ProcessId, ThreadId;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateProcessW(string application, char[] commandLine, IntPtr processSecurity, IntPtr threadSecurity,
            bool inheritHandles, uint flags, IntPtr environment, string folder, in StartupInfo startup, out ProcessInformation process);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);

        public static void Start(ModernMenuNode node, IReadOnlyList<string> paths)
        {
            var thread = new Thread(() =>
            {
                try
                {
                    Launch(node, paths);
                }
                catch (Win32Exception error) when (error.NativeErrorCode == CancelledByUser)
                {
                    // Se canceló el permiso de Windows.
                }
                catch (Exception error)
                {
                    MessageBoxW(IntPtr.Zero, $"No se pudo abrir «{node.Title}».\n\n{error.Message}", "ShellEd", MessageError | MessageForeground);
                }
                finally
                {
                    ProcessLifetime.Release();
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            // El permiso de administrador o el aviso de error pueden estar abiertos más tiempo del que Windows espera.
            ProcessLifetime.Hold();
            thread.Start();
        }

        internal static void Launch(ModernMenuNode node, IReadOnlyList<string> paths)
        {
            string executable = Environment.ExpandEnvironmentVariables(node.Executable ?? string.Empty).Trim().Trim('"').Trim();
            if (executable.Length == 0) throw new InvalidOperationException("La entrada no tiene programa.");
            if (CommandArguments.IsBatchFile(executable)) throw new InvalidOperationException(CommandArguments.BatchFileMessage);

            string parameters = Environment.ExpandEnvironmentVariables(node.Parameters ?? string.Empty);
            if (!CommandArguments.UsesPath(parameters))
            {
                Run(executable, parameters, paths.Count > 0 ? paths[0] : null);
                return;
            }

            if (paths.Count == 0) throw new InvalidOperationException("Windows no ha indicado ningún archivo ni carpeta.");
            // Como en el menú clásico, se abre una vez por cada elemento seleccionado.
            foreach (string path in paths)
            {
                Run(executable, CommandArguments.Replace(parameters, path), path);
            }
        }

        private static void Run(string executable, string arguments, string path)
        {
            string folder = path == null ? null : Directory.Exists(path) ? path : Path.GetDirectoryName(path);
            if (!Directory.Exists(folder)) folder = null;
            try
            {
                Create(executable, arguments, folder);
            }
            catch (Win32Exception error) when (error.NativeErrorCode == ElevationRequired)
            {
                // El programa necesita administrador: Windows pide el permiso.
                Process.Start(new ProcessStartInfo(executable)
                {
                    Arguments = arguments,
                    UseShellExecute = true,
                    WorkingDirectory = folder ?? string.Empty
                })?.Dispose();
            }
        }

        /// <summary>
        /// Process.Start no permite indicar el modo de error, y el programa heredaría el de este proceso: sus fallos dejarían
        /// de informarse. Véase <see cref="ErrorReporting"/>.
        /// </summary>
        private static void Create(string executable, string arguments, string folder)
        {
            char[] commandLine = $"\"{executable}\" {arguments}\0".ToCharArray();
            var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
            if (!CreateProcessW(null, commandLine, IntPtr.Zero, IntPtr.Zero, false, DefaultErrorMode, IntPtr.Zero, folder, startup, out ProcessInformation process))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            CloseHandle(process.Thread);
            CloseHandle(process.Process);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace ShellEd.ExplorerExtension
{
    /// <summary>Entrada del menú moderno. Lee su contenido en cada consulta, así que editarla no exige reiniciar nada.</summary>
    public abstract class MenuCommand : IExplorerCommand, IObjectWithSite
    {
        private const int Ok = 0;
        private const int NotImplemented = unchecked((int)0x80004001);
        private const int Fail = unchecked((int)0x80004005);
        private const int StateHidden = 2;
        private const int FlagHasSubCommands = 1;

        private volatile MenuSite site;

        static MenuCommand() => ErrorReporting.Disable();

        internal abstract ModernMenuNode ReadNode();

        /// <summary>Solo las entradas del primer nivel deciden dónde aparecen.</summary>
        internal virtual bool IsRoot => false;

        public int SetSite(IntPtr newSite) => Watchdog.Run(() =>
        {
            site = newSite == IntPtr.Zero || !IsRoot ? null : MenuSite.Read(newSite);
            return Ok;
        });

        public int GetSite(ref Guid id, out IntPtr current)
        {
            current = IntPtr.Zero;
            return Fail;
        }

        public int GetTitle(IntPtr items, out IntPtr name)
        {
            IntPtr result = IntPtr.Zero;
            int code = Watchdog.Run(() =>
            {
                result = Marshal.StringToCoTaskMemUni(ReadNode().Title);
                return Ok;
            });
            name = result;
            return code;
        }

        public int GetIcon(IntPtr items, out IntPtr icon)
        {
            IntPtr result = IntPtr.Zero;
            int code = Watchdog.Run(() =>
            {
                string location = ReadNode().Icon;
                if (string.IsNullOrWhiteSpace(location)) return NotImplemented;
                result = Marshal.StringToCoTaskMemUni(Environment.ExpandEnvironmentVariables(location.Replace("\"", string.Empty).Trim()));
                return Ok;
            });
            icon = result;
            return code;
        }

        public int GetToolTip(IntPtr items, out IntPtr tip)
        {
            tip = IntPtr.Zero;
            return NotImplemented;
        }

        public int GetCanonicalName(out Guid name)
        {
            name = Guid.Empty;
            return Ok;
        }

        public int GetState(IntPtr items, int okToBeSlow, out int state)
        {
            int result = 0;
            Watchdog.Run(() =>
            {
                // Si algo falla, la entrada queda oculta en vez de aparecer donde no debe.
                result = StateHidden;
                ModernMenuNode node = ReadNode();
                if (!IsRoot || MenuVisibility.IsVisible(node, items, site)) result = 0;
                return Ok;
            });
            state = result;
            return Ok;
        }

        public int GetFlags(out int flags)
        {
            int result = 0;
            int code = Watchdog.Run(() =>
            {
                result = ReadNode().IsMenu ? FlagHasSubCommands : 0;
                return Ok;
            });
            flags = result;
            return code;
        }

        public int EnumSubCommands(out IntPtr commands)
        {
            IntPtr result = IntPtr.Zero;
            int code = Watchdog.Run(() =>
            {
                ModernMenuNode node = ReadNode();
                if (!node.IsMenu) return NotImplemented;
                result = Marshal.GetComInterfaceForObject(new ChildCommands(node.Children, 0), typeof(IEnumExplorerCommand));
                return Ok;
            });
            commands = result;
            return code;
        }

        public int Invoke(IntPtr items, IntPtr bindContext) => Watchdog.Run(() =>
        {
            ModernMenuNode node = ReadNode();
            if (node.IsMenu) return Ok;

            List<string> paths = ShellSelection.Read(items, MenuVisibility.MaximumSelection).ConvertAll(item => item.Path);
            if (paths.Count == 0 && site?.Folder != null) paths.Add(site.Folder);
            // El programa se abre aparte para no hacer esperar al Explorador.
            CommandLauncher.Start(node, paths);
            return Ok;
        });
    }

    /// <summary>Entrada del primer nivel, con su contenido en el archivo de su hueco.</summary>
    public abstract class SlotCommand : MenuCommand
    {
        private static readonly string DataFolder = Path.GetFullPath(
            Path.Combine(Path.GetDirectoryName(typeof(SlotCommand).Assembly.Location), "..", "data"));

        internal override bool IsRoot => true;

        internal override ModernMenuNode ReadNode()
        {
            return ModernMenuNode.Read(Path.Combine(DataFolder, GetType().GUID.ToString("D") + ".json"));
        }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None), Guid("0f3b8f0c-6a0e-4c53-9a0b-3d2f1f8a7c01")]
    public sealed class ChildCommand : MenuCommand
    {
        private readonly ModernMenuNode node;

        internal ChildCommand(ModernMenuNode node)
        {
            this.node = node;
        }

        internal override ModernMenuNode ReadNode() => node;
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None), Guid("0f3b8f0c-6a0e-4c53-9a0b-3d2f1f8a7c02")]
    public sealed class ChildCommands : IEnumExplorerCommand
    {
        private readonly List<ModernMenuNode> nodes;
        private int index;

        internal ChildCommands(List<ModernMenuNode> nodes, int index)
        {
            this.nodes = nodes;
            this.index = index;
        }

        public int Next(uint count, IntPtr commands, IntPtr fetched)
        {
            int done = 0;
            for (; done < count && index < nodes.Count; done++, index++)
            {
                Marshal.WriteIntPtr(commands, done * IntPtr.Size,
                    Marshal.GetComInterfaceForObject(new ChildCommand(nodes[index]), typeof(IExplorerCommand)));
            }
            if (fetched != IntPtr.Zero) Marshal.WriteInt32(fetched, done);
            return done == count ? 0 : 1;
        }

        public int Skip(uint count)
        {
            long target = index + (long)count;
            index = (int)Math.Min(nodes.Count, target);
            return target <= nodes.Count ? 0 : 1;
        }

        public int Reset()
        {
            index = 0;
            return 0;
        }

        public int Clone(out IntPtr copy)
        {
            copy = Marshal.GetComInterfaceForObject(new ChildCommands(nodes, index), typeof(IEnumExplorerCommand));
            return 0;
        }
    }
}

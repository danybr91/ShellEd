using System.Collections.Generic;

namespace ShellEd
{
    /// <summary>Describe el origen y los valores originales de una entrada del Registro.</summary>
    public sealed class MenuEntryRegistryLocation
    {
        public string RegistryRoot { get; set; }
        public string ScopePath { get; set; }
        public string KeyName { get; set; }
        public string Identity { get { return RegistryRoot + "\\" + ScopePath + "\\" + KeyName; } }
        public MenuEntryRegistrySource Source { get; set; }
        public bool HasCurrentUser { get; set; }
        public bool HasLocalMachine { get; set; }
        public bool IsExtended { get; set; }
        public bool IsLegacyShellEd { get; set; }
        public MenuEntryKind OriginalKind { get; set; }
        public string OriginalName { get; set; }
        public string ResolvedOriginalName { get; set; }
        public string OriginalExecutable { get; set; }
        public string OriginalParameters { get; set; }
        public string OriginalCommandLine { get; set; }
        public string OriginalIcon { get; set; }
        public List<string> OriginalChildren { get; set; }

        /// <summary>Elementos del menú que ShellEd no puede mostrar y conserva como están.</summary>
        public List<string> ReadOnlyChildren { get; set; } = new List<string>();
        public MenuRegistryKeySnapshot Snapshot { get; set; }

        public MenuEntryRegistryLocation Clone()
        {
            return new MenuEntryRegistryLocation
            {
                RegistryRoot = RegistryRoot,
                ScopePath = ScopePath,
                KeyName = KeyName,
                Source = Source,
                HasCurrentUser = HasCurrentUser,
                HasLocalMachine = HasLocalMachine,
                IsExtended = IsExtended,
                IsLegacyShellEd = IsLegacyShellEd,
                OriginalKind = OriginalKind,
                OriginalName = OriginalName,
                ResolvedOriginalName = ResolvedOriginalName,
                OriginalExecutable = OriginalExecutable,
                OriginalParameters = OriginalParameters,
                OriginalCommandLine = OriginalCommandLine,
                OriginalIcon = OriginalIcon,
                OriginalChildren = OriginalChildren == null ? new List<string>() : new List<string>(OriginalChildren),
                ReadOnlyChildren = new List<string>(ReadOnlyChildren),
                Snapshot = Snapshot?.Clone()
            };
        }
    }
}

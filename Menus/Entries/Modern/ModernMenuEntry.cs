using System;
using System.Collections.Generic;
using System.Linq;

namespace ShellEd
{
    public sealed class ModernMenuEntry : MenuEntry, IModernPlacement
    {
        internal ModernMenuEntry(string package, string verb, string itemType, string classId, string family = null)
        {
            Package = package;
            Family = family;
            placement = ModernMenuPreferences.ReadPlacement(family);
            Name = verb;
            ItemType = itemType;
            ClassId = classId;
            Origin = package;
            Verb = classId;
        }

        private ModernPlacement placement;

        public string Package { get; }
        internal string Family { get; }
        string IModernPlacement.Family => Family;
        ModernPlacement IModernPlacement.Placement
        {
            get => placement;
            set => placement = value;
        }
        public string ItemType { get; }

        /// <summary>Extensiones de archivo en las que sale este mismo comando. Ninguna, si sale en todos los archivos.</summary>
        internal IReadOnlyList<string> Extensions { get; private set; } = Array.Empty<string>();

        /// <summary>Un comando puede estar declarado para varios tipos: cada uno es una entrada.</summary>
        internal static void AssignExtensions(IEnumerable<ModernMenuEntry> entries)
        {
            foreach (var group in entries.GroupBy(entry => (entry.Package, entry.ClassId)))
            {
                if (group.Any(entry => entry.Is("*") || entry.Is("AllFileSystemObjects"))) continue;
                List<string> types = group.Select(entry => entry.ItemType).Where(type => type.StartsWith('.')).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList();
                foreach (ModernMenuEntry entry in group.Where(entry => entry.ItemType.StartsWith('.'))) entry.Extensions = types;
            }
        }

        private bool Is(string value) => string.Equals(ItemType, value, StringComparison.OrdinalIgnoreCase);
        public string ClassId { get; }

        public override bool IsFromOtherApp => true;
        public override bool CanEdit => false;
        public override bool CanShowHide => false;
        public override bool CanMove => false;
        public override bool CanReorder => false;

        internal bool Matches(MenuEditorMode mode, bool desktop, string extension)
        {
            if (mode == MenuEditorMode.Background)
            {
                // El Escritorio también muestra las extensiones del fondo de las carpetas.
                return Is(@"Directory\Background") || (desktop && Is("DesktopBackground"));
            }

            if (mode == MenuEditorMode.Folder)
            {
                return Is("Directory") || Is("Folder") || Is("AllFileSystemObjects");
            }

            return Is("*") || Is("AllFileSystemObjects") || (extension != null && Is(extension));
        }
    }
}

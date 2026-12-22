using System.Linq;

namespace ShellEd
{
    /// <summary>Entrada del menú moderno creada con ShellEd, que se puede editar.</summary>
    public sealed class OwnModernMenuEntry : MenuEntry
    {
        /// <summary>Hueco que ocupa en el menú, o 0 si todavía no se ha guardado.</summary>
        internal int Slot { get; set; }

        /// <summary>Sitios en los que aparece. Los comandos de un submenú no lo usan.</summary>
        internal ModernMenuNode Scope { get; } = new();

        public override bool CanEdit => true;
        public override bool CanShowHide => false;
        public override bool CanMove => false;
        public override bool CanReorder => true;

        internal static OwnModernMenuEntry FromNode(ModernMenuNode node, int slot = 0)
        {
            var entry = new OwnModernMenuEntry
            {
                Slot = slot,
                Name = node.Title,
                Icon = node.Icon,
                Executable = node.Executable,
                Parameters = node.Parameters,
                Kind = node.Children != null ? MenuEntryKind.Menu : MenuEntryKind.Command
            };
            entry.Scope.Places = node.Places?.ToList();
            entry.Scope.Extensions = node.Extensions?.ToList();
            foreach (ModernMenuNode child in node.Children ?? Enumerable.Empty<ModernMenuNode>())
            {
                entry.Children.Add(FromNode(child));
            }
            return entry;
        }

        internal ModernMenuNode ToNode() => new()
        {
            Title = Name,
            Icon = string.IsNullOrWhiteSpace(Icon) ? null : Icon,
            Executable = IsMenu ? null : Executable,
            Parameters = IsMenu ? null : Parameters,
            Places = Scope.Places?.ToList(),
            Extensions = Scope.Extensions?.ToList(),
            Children = IsMenu ? Children.OfType<OwnModernMenuEntry>().Select(child => child.ToNode()).ToList() : null
        };

        internal OwnModernMenuEntry Duplicate() => FromNode(ToNode());
    }
}

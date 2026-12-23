using System.Linq;

namespace ShellEd
{
    /// <summary>Entrada del menú moderno creada con ShellEd, que se puede editar.</summary>
    public sealed class OwnModernMenuEntry : MenuEntry
    {
        private int slot;
        private ModernPlacement placement;

        /// <summary>Posición con la que está guardado un comando dentro de su menú, o -1 si todavía no se ha guardado.</summary>
        internal int SavedIndex { get; private set; } = -1;

        /// <summary>Anota que los comandos de este menú están guardados como están ahora.</summary>
        internal void MarkChildrenSaved()
        {
            for (int index = 0; index < Children.Count; index++) ((OwnModernMenuEntry)Children[index]).SavedIndex = index;
        }

        /// <summary>Actualiza las posiciones guardadas después de quitar un comando.</summary>
        internal void ForgetSavedChild(int savedIndex)
        {
            foreach (OwnModernMenuEntry child in Children)
            {
                if (child.SavedIndex > savedIndex) child.SavedIndex--;
            }
        }

        /// <summary>Hueco que ocupa en el menú, o 0 si todavía no se ha guardado.</summary>
        internal int Slot
        {
            get => slot;
            set
            {
                if (slot == value) return;
                slot = value;
                OnPropertyChanged(nameof(Badge));
                UpdatePlacement();
            }
        }

        /// <summary>El mismo nombre que muestra Windows en su Configuración, sin «ShellEd».</summary>
        public override string Badge => slot > 0 ? $"Menú {slot:D3}" : null;

        public override string PlacementText => placement switch
        {
            ModernPlacement.MainMenu => "Principal",
            ModernPlacement.Extensions => "Extensiones",
            _ => null
        };

        /// <summary>Vuelve a leer lo elegido en la Configuración de Windows.</summary>
        internal void UpdatePlacement()
        {
            ModernPlacement current = ModernMenuPlacement.Read(slot);
            if (placement == current) return;
            placement = current;
            OnPropertyChanged(nameof(PlacementText));
        }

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

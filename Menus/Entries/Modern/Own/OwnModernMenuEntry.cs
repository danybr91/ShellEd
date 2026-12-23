using System.Linq;

namespace ShellEd
{
    /// <summary>Entrada del menú moderno creada con ShellEd, que se puede editar.</summary>
    public sealed class OwnModernMenuEntry : MenuEntry, IModernPlacement
    {
        private int slot;
        private ModernPlacement placement;
        private ModernPlacement savedPlacement;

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
            }
        }

        /// <summary>El mismo nombre que muestra Windows en su Configuración, sin «ShellEd».</summary>
        public override string Badge => slot > 0 ? $"Menú {slot:D3}" : null;

        string IModernPlacement.Family => slot > 0 ? ModernPackageBuilder.GetFamilyName(slot) : null;

        ModernPlacement IModernPlacement.Placement
        {
            get => placement;
            set => placement = value;
        }

        /// <summary>Vuelve a leer lo elegido en la Configuración de Windows, salvo que haya un cambio sin guardar.</summary>
        internal void UpdatePlacement(bool force = false)
        {
            if (!force && (slot == 0 || placement != savedPlacement)) return;
            placement = savedPlacement = ModernMenuPreferences.ReadPlacement(((IModernPlacement)this).Family);
        }

        /// <summary>Sitio de una entrada nueva: el de Windows, o el menú principal si ahí no saldría.</summary>
        internal void SetDefaultPlacement()
        {
            placement = !ModernMenuPreferences.IsSupported ? ModernPlacement.Unknown
                : ModernMenuPreferences.ShowsExtensions ? ModernPlacement.Extensions : ModernPlacement.MainMenu;
        }

        /// <summary>Guarda dónde sale. Va con el hueco, que puede cambiar al ordenar o haber sido de otra entrada.</summary>
        internal void SavePlacement()
        {
            string family = ((IModernPlacement)this).Family;
            if (placement != ModernPlacement.Unknown && ModernMenuPreferences.ReadPlacement(family) != placement) ModernMenuPreferences.WritePlacement(family, placement);
            savedPlacement = placement;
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

        internal OwnModernMenuEntry Duplicate()
        {
            OwnModernMenuEntry copy = FromNode(ToNode());
            copy.placement = placement;
            return copy;
        }
    }
}

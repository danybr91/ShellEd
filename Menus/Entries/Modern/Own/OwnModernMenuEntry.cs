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

        /// <summary>Datos guardados, sin los comandos que contenga, o null si es nueva.</summary>
        private ModernMenuNode saved;

        /// <summary>Extensiones con las que está guardada, para saber si han cambiado.</summary>
        internal string SavedExtensions => string.Join(",", saved?.Extensions ?? new());

        /// <summary>Número de comandos que tiene guardados. Cambia también cuando se guarda solo su contenido.</summary>
        private int savedChildCount;

        /// <summary>Anota que los datos de la entrada están guardados como están ahora.</summary>
        internal void MarkSaved(int savedIndex = -1)
        {
            saved = ToNode();
            SavedIndex = savedIndex;
            // Dónde sale solo se elige en el primer nivel: el contenido va con su menú.
            if (savedIndex >= 0) savedPlacement = placement;
        }

        internal void MarkMoved(int savedIndex) => SavedIndex = savedIndex;

        internal void MarkContentSaved(int count) => savedChildCount = count;

        /// <summary>Copia que hay en «Entradas quitadas», que sobra si la entrada vuelve al menú.</summary>
        internal string RemovedCopy { get; set; }

        /// <summary>Anota que ya no está guardada, ni ella ni su contenido. Si vuelve al menú, se guarda como nueva.</summary>
        internal void MarkRemoved(string copy = null)
        {
            Slot = 0;
            SavedIndex = -1;
            saved = null;
            RemovedCopy = copy;
            foreach (OwnModernMenuEntry child in Children) child.MarkRemoved();
        }

        /// <summary>Anota que el menú que lo contenía se ha quitado.</summary>
        internal void ForgetRemovedMenu()
        {
            if (SavedIndex >= 0) MarkRemoved(RemovedCopy);
        }

        /// <summary>Indica si sus datos guardados no son los que ShellEd leyó o guardó.</summary>
        internal bool HasExternalChanges(ModernMenuNode disk, bool includesChildren) =>
            saved != null && (!HasSameData(disk, saved) || (includesChildren && (disk.Children?.Count ?? 0) != savedChildCount));

        private static bool HasSameData(ModernMenuNode first, ModernMenuNode second) => first.Title == second.Title && first.Icon == second.Icon
            && first.Executable == second.Executable && first.Parameters == second.Parameters
            && (first.Extensions ?? new()).SequenceEqual(second.Extensions ?? new(), System.StringComparer.OrdinalIgnoreCase);

        /// <summary>Anota que todo está guardado como está ahora, también los comandos de este menú.</summary>
        internal void MarkAllSaved()
        {
            MarkSaved();
            MarkContentSaved(Children.Count);
            for (int index = 0; index < Children.Count; index++) ((OwnModernMenuEntry)Children[index]).MarkSaved(index);
        }

        /// <summary>Indica si tiene cambios sin guardar, sin contar los de los comandos que contenga.</summary>
        internal bool HasOwnChanges
        {
            get
            {
                return saved == null || placement != savedPlacement || !HasSameData(ToNode(), saved);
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

        /// <summary>Lee dónde sale ahora en Windows, sin tocar lo que se haya elegido.</summary>
        internal void ReadSavedPlacement()
        {
            bool isPending = placement != savedPlacement;
            savedPlacement = ModernMenuPreferences.ReadPlacement(((IModernPlacement)this).Family);
            if (!isPending) placement = savedPlacement;
        }

        /// <summary>
        /// Guarda dónde sale: lo elegido o, si no se incluye, lo que ya tenía. Va con el hueco, que puede cambiar al
        /// ordenar o haber sido de otra entrada.
        /// </summary>
        internal void SavePlacement(bool includesChange)
        {
            ModernPlacement value = includesChange ? placement : savedPlacement;
            string family = ((IModernPlacement)this).Family;
            if (value != ModernPlacement.Unknown && ModernMenuPreferences.ReadPlacement(family) != value) ModernMenuPreferences.WritePlacement(family, value);
            savedPlacement = value;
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
                Created = AddedEntry.ParseDate(node.Created),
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
            Created = AddedEntry.FormatDate(Created),
            Children = IsMenu ? Children.OfType<OwnModernMenuEntry>().Select(child => child.ToNode()).ToList() : null
        };

        internal OwnModernMenuEntry Duplicate()
        {
            OwnModernMenuEntry copy = FromNode(ToNode());
            copy.CopyPlacement(this);
            return copy;
        }

        internal void CopyPlacement(OwnModernMenuEntry source)
        {
            // Un comando de un submenú no tiene sitio propio.
            if (source.placement == ModernPlacement.Unknown) SetDefaultPlacement();
            else placement = source.placement;
        }
    }
}

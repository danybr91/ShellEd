using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace ShellEd
{
    /// <summary>Entradas propias del menú moderno.</summary>
    public partial class MainWindow
    {
        /// <summary>Todas las entradas propias, en su orden. Cada menú muestra las que le corresponden.</summary>
        private readonly ObservableCollection<MenuEntry> modernEntries = new ObservableCollection<MenuEntry>();
        private ModernMenuService modernMenu = new ModernMenuService();
        private int unreadableModernEntries;

        private IEnumerable<ObservableCollection<MenuEntry>> AllEntries => entriesByMode.Values.Append(modernEntries);

        private void LoadModernEntries()
        {
            modernEntries.Clear();
            if (!SupportsModernMenu) return;
            foreach (var (slot, node) in modernMenu.Load(out unreadableModernEntries))
            {
                OwnModernMenuEntry entry = OwnModernMenuEntry.FromNode(node, slot);
                entry.MarkChildrenSaved();
                entry.UpdatePlacement(true);
                modernEntries.Add(entry);
                LoadModernIcons(entry);
            }
        }

        private static void LoadModernIcons(MenuEntry entry)
        {
            ShellDisplayResolver.LoadIconAsync(entry);
            foreach (MenuEntry child in entry.Children) ShellDisplayResolver.LoadIconAsync(child);
        }

        private IEnumerable<MenuEntry> GetVisibleModernEntries()
        {
            string extension = GetModernPreviewExtension();
            return modernEntries.OfType<OwnModernMenuEntry>()
                .Where(entry => ModernMenuScope.Matches(entry.Scope, extendedBaseMode, isDesktopContext, extension));
        }

        private OwnModernMenuEntry CreateModernEntry(string name, MenuEntryKind kind)
        {
            var entry = new OwnModernMenuEntry { Name = name, Kind = kind, Executable = string.Empty };
            entry.SetDefaultPlacement();
            string extension = extendedBaseMode == MenuEditorMode.File && previewFileByExtension ? GetModernPreviewExtension() : null;
            if (navigationPath.Count == 0) ModernMenuScope.Assign(entry.Scope, extendedBaseMode, isDesktopContext, extension);
            return entry;
        }

        private readonly ModernPreviewComposer modernPreviewComposer = new ModernPreviewComposer();
        private IList<ModernMenuEntry> modernPreviewExtensions = new List<ModernMenuEntry>();

        private bool ShowsModernRoot => IsModernMenu && navigationPath.Count == 0;

        public string ModernPreviewNote => "Lo atenuado es de Windows o de otras aplicaciones. Los comandos de Windows son una muestra, y Windows decide el orden final."
            + (ModernMenuPreferences.ShowsExtensions ? null
                : "\nEn la Configuración de Windows está desactivado el submenú de extensiones: lo que no está en el menú principal no sale.");

        /// <summary>Cambios sin guardar de otras aplicaciones, por familia de paquete.</summary>
        private readonly Dictionary<string, ModernPlacement> modernPlacements = new Dictionary<string, ModernPlacement>();

        private IModernPlacement SelectedPlacement => ShowsModernRoot ? SelectedEntry as IModernPlacement : null;
        public bool ShowsPlacement => SelectedPlacement != null;
        public bool CanChangePlacement => SelectedPlacement is { } item && item.Placement != ModernPlacement.Unknown;
        public bool IsPlacedInMainMenu => SelectedPlacement?.Placement == ModernPlacement.MainMenu;
        public bool IsPlacedInExtensions => SelectedPlacement?.Placement == ModernPlacement.Extensions;

        public string PlacementNote
        {
            get
            {
                if (SelectedPlacement is not { } item) return null;
                if (item.Placement == ModernPlacement.Unknown)
                {
                    return ModernMenuPreferences.IsSupported
                        ? "Windows guarda esta opción con un formato que ShellEd no conoce. Elígelo en la Configuración de Windows."
                        : "Esta versión de Windows no permite elegirlo.";
                }

                string note = item is ModernMenuEntry ? "Se aplica a todas las entradas de esta aplicación." : null;
                if (item.Placement == ModernPlacement.Extensions && !ModernMenuPreferences.ShowsExtensions)
                {
                    note = (note == null ? null : note + "\n") + "Ahora no sale en el menú: el submenú de extensiones está desactivado en la Configuración de Windows.";
                }
                return note;
            }
        }

        private void Placement_Click(object sender, RoutedEventArgs e)
        {
            SetPlacement(((FrameworkElement)e.OriginalSource).Tag as string == "Main" ? ModernPlacement.MainMenu : ModernPlacement.Extensions);
        }

        /// <summary>Cambia en la simulación dónde sale la entrada elegida.</summary>
        private void SetPlacement(ModernPlacement placement)
        {
            IModernPlacement item = SelectedPlacement;
            if (!CanChangePlacement || item.Placement == placement) return;
            ModernPlacement previous = item.Placement;
            void Apply(ModernPlacement value)
            {
                item.Placement = value;
                if (item is ModernMenuEntry)
                {
                    if (ModernMenuPreferences.ReadPlacement(item.Family) == value) modernPlacements.Remove(item.Family);
                    else modernPlacements[item.Family] = value;
                }
                RefreshPreviewLocally();
                NotifyPlacement();
            }

            Apply(placement);
            undoRedoService.Record(() => Apply(previous), () => Apply(placement), owner: item);
            StatusText = "Cambios en la simulación. Guarda para aplicar el cambio.";
        }

        private void NotifyPlacement()
        {
            OnPropertyChanged(nameof(ShowsPlacement));
            OnPropertyChanged(nameof(CanChangePlacement));
            OnPropertyChanged(nameof(IsPlacedInMainMenu));
            OnPropertyChanged(nameof(IsPlacedInExtensions));
            OnPropertyChanged(nameof(PlacementNote));
        }

        private void SaveModernPlacements()
        {
            foreach (OwnModernMenuEntry entry in modernEntries.OfType<OwnModernMenuEntry>().Where(entry => entry.Slot > 0)) entry.SavePlacement();
            foreach (var (family, placement) in modernPlacements)
            {
                if (ModernMenuPreferences.ReadPlacement(family) != placement) ModernMenuPreferences.WritePlacement(family, placement);
            }
            modernPlacements.Clear();
        }

        /// <summary>Muestra el menú moderno completo. Si no ha cambiado, no toca la vista previa.</summary>
        private void FillModernPreview()
        {
            OnPropertyChanged(nameof(ModernPreviewNote));
            foreach (IModernPlacement entry in modernPreviewExtensions)
            {
                entry.Placement = entry.Family != null && modernPlacements.TryGetValue(entry.Family, out ModernPlacement pending)
                    ? pending : ModernMenuPreferences.ReadPlacement(entry.Family);
            }
            var preview = modernPreviewComposer.Compose(modernPreviewExtensions, CurrentEntries, extendedBaseMode, isDesktopContext, GetModernPreviewExtension());
            if (!preview.SequenceEqual(previewMenuEntries)) FillPreview(preview);
        }

        /// <summary>Guarda las entradas propias. Si falla, el menú queda como estaba y se conservan los cambios en la ventana.</summary>
        private bool SaveModernEntries()
        {
            IList<string> errors = null;
            try
            {
                var entries = modernEntries.Cast<OwnModernMenuEntry>().ToList();
                var nodes = entries.Select(entry => (entry.Slot, entry.ToNode())).ToList();
                ProgressDialog.Run(this, "Guardando el menú moderno…", () => errors = modernMenu.Save(nodes));
                if (errors.Count == 0)
                {
                    // El orden del menú es el de los huecos, así que cambian de entrada al ordenar.
                    var slots = modernMenu.Load(out _).Select(item => item.Slot).ToList();
                    for (int index = 0; index < entries.Count; index++)
                    {
                        entries[index].Slot = slots[index];
                        entries[index].MarkChildrenSaved();
                    }
                    return true;
                }
            }
            catch (Exception error)
            {
                MessageBox.Show(this, "No se pudieron guardar los cambios del menú moderno.\n\n" + error.Message,
                    "Error al guardar", MessageBoxButton.OK, MessageBoxImage.Error);
                StatusText = "No se pudieron guardar los cambios.";
                return false;
            }

            undoRedoService.Clear();
            ReloadModernMenu();
            MessageBox.Show(this, "No se pudieron quitar estas entradas, que siguen en el menú:\n\n" + string.Join("\n", errors),
                "Menú moderno", MessageBoxButton.OK, MessageBoxImage.Warning);
            return true;
        }

        /// <summary>Quita del menú lo que esté guardado de esta entrada. Devuelve falso si todavía no lo estaba.</summary>
        private bool RemoveSavedModernEntry(OwnModernMenuEntry entry, OwnModernMenuEntry menu)
        {
            int slot = (menu ?? entry).Slot;
            if (slot == 0 || (menu != null && entry.SavedIndex < 0)) return false;
            ProgressDialog.Run(this, "Quitando el elemento del menú moderno…", () => modernMenu.Remove(slot, menu == null ? -1 : entry.SavedIndex));
            menu?.ForgetSavedChild(entry.SavedIndex);
            return true;
        }

        private void ReloadModernMenu()
        {
            LoadModernEntries();
            if (IsModernMenu) SetMode(currentMode);
        }

        private void DuplicateModernEntry(OwnModernMenuEntry source)
        {
            if (navigationPath.Count == 0)
            {
                if (!ResolvePendingChanges("Hay cambios sin guardar. ¿Quieres guardarlos antes de duplicar la entrada?")) return;
                if (!modernEntries.Contains(source))
                {
                    SelectWithoutPrompt(null);
                    StatusText = "No se ha duplicado la entrada porque ya no existe.";
                    return;
                }
                if (!EnsureModernSlot() || !EnsureModernCertificate()) return;
            }

            OwnModernMenuEntry copy = source.Duplicate();
            copy.Name = CreateCopyName(source.Name, CurrentEntries);
            ObservableCollection<MenuEntry> entries = GetEditableEntries(source);
            InsertNewEntry(copy, () => entries.Insert(entries.IndexOf(source) + 1, copy));
            LoadModernIcons(copy);
            StatusText = "Entrada duplicada en la simulación. Edita la copia y guarda para aplicar el cambio.";
        }

        internal bool HasFreeModernSlot => modernEntries.Count + unreadableModernEntries < ModernMenuSlots.Count;

        private bool EnsureModernSlot()
        {
            if (HasFreeModernSlot) return true;
            MessageBox.Show(this, ModernMenuService.FullMessage, "Menú moderno", MessageBoxButton.OK, MessageBoxImage.Information);
            StatusText = "No quedan huecos en el menú moderno.";
            return false;
        }

        private bool EnsureModernCertificate()
        {
            if (ModernCertificateDialog.Ensure(this, modernMenu)) return true;
            StatusText = "Para añadir entradas al menú moderno hace falta el certificado de ShellEd.";
            return false;
        }

        /// <summary>Al abrir ShellEd: actualiza el componente si hace falta y propone el certificado, una sola vez.</summary>
        private async void StartModernMenu()
        {
            if (!SupportsModernMenu) return;
            try
            {
                if (!AppSettingsStore.LoadModernCertificateOffered() && modernMenu.GetCertificateState() == ModernCertificateState.Missing)
                {
                    await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    AppSettingsStore.SaveModernCertificateOffered();
                    if (IsLoaded) ModernCertificateDialog.Ensure(this, modernMenu);
                }
                await Task.Run(modernMenu.UpdateComponent);
            }
            catch (Exception error)
            {
                StatusText = "No se pudo preparar el menú moderno: " + error.Message;
            }
        }
    }
}

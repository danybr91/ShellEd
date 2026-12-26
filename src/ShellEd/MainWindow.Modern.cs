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
            foreach (MenuEntry entry in knownEntries.Keys.OfType<OwnModernMenuEntry>().ToList()) knownEntries.Remove(entry);
            if (!SupportsModernMenu) return;
            foreach (var (slot, node) in modernMenu.Load(out unreadableModernEntries))
            {
                OwnModernMenuEntry entry = OwnModernMenuEntry.FromNode(node, slot);
                entry.UpdatePlacement(true);
                entry.MarkAllSaved();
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
            if (navigationPath.Count == 0) ModernMenuScope.Assign(entry.Scope, extendedBaseMode, isDesktopContext, SpecificExtension);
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
            if (CanChangePlacement && SelectedPlacement.Placement != placement) ChangePlacement(SelectedPlacement, placement);
        }

        private void ChangePlacement(IModernPlacement item, ModernPlacement placement)
        {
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
            undoRedoService.Record(DescribePlacement(item, placement),
                () => Apply(previous), () => Apply(placement), owner: item);
            StatusText = "Cambios en la simulación. Guarda para aplicar el cambio.";
        }

        private string DescribePlacement(IModernPlacement item, ModernPlacement placement) =>
            Describe((MenuEntry)item) + (placement == ModernPlacement.MainMenu ? " movido al menú principal" : " movido a Extensiones");

        private void NotifyPlacement()
        {
            OnPropertyChanged(nameof(ShowsPlacement));
            OnPropertyChanged(nameof(CanChangePlacement));
            OnPropertyChanged(nameof(IsPlacedInMainMenu));
            OnPropertyChanged(nameof(IsPlacedInExtensions));
            OnPropertyChanged(nameof(PlacementNote));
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
            var preview = modernPreviewComposer.Compose(modernPreviewExtensions, RootEntries, extendedBaseMode, isDesktopContext, GetModernPreviewExtension());
            if (!preview.SequenceEqual(previewMenuEntries)) FillPreview(preview);
            else UpdatePendingChanges();
        }

        private void DuplicateModernEntry(OwnModernMenuEntry source)
        {
            if (navigationPath.Count == 0 && (!EnsureModernSlot() || !EnsureModernCertificate())) return;

            OwnModernMenuEntry copy = source.Duplicate();
            copy.Name = CreateCopyName(source.Name, CurrentEntries);
            ObservableCollection<MenuEntry> entries = GetEditableEntries(source);
            InsertNewEntry(copy, Describe(source) + " duplicado", () => entries.Insert(entries.IndexOf(source) + 1, copy));
            LoadModernIcons(copy);
            StatusText = "Entrada duplicada en la simulación. Edita la copia y guarda para aplicar el cambio.";
        }

        /// <summary>El hueco de una entrada quitada no queda libre hasta que se guarda el menú.</summary>
        private int UnsavedFreeSlots => removedEntries.Count(item => item.Value == null && item.Key is OwnModernMenuEntry);

        internal bool HasFreeModernSlot => modernEntries.Count + UnsavedFreeSlots + unreadableModernEntries < ModernMenuSlots.Count;

        private string NoSlotMessage => UnsavedFreeSlots == 0 ? ModernMenuService.FullMessage
            : "No quedan huecos libres. Guarda el menú para liberar los de las entradas que has quitado.";

        private bool EnsureModernSlot()
        {
            if (HasFreeModernSlot) return true;
            MessageDialog.Show(this, NoSlotMessage, "Menú moderno", MessageBoxButton.OK, MessageBoxImage.Information);
            StatusText = "No quedan huecos en el menú moderno.";
            return false;
        }

        private bool EnsureModernCertificate()
        {
            if (ModernCertificateDialog.Ensure(this, modernMenu))
            {
                UpdateRenewalNotice();
                return true;
            }
            StatusText = "Para añadir entradas al menú moderno hace falta el certificado de ShellEd.";
            return false;
        }

        private void RenewalNotice_Renew(object sender, EventArgs e)
        {
            ModernCertificateDialog.Renew(this, modernMenu);
            UpdateRenewalNotice();
        }

        /// <summary>
        /// El certificado también se puede renovar desde «Configuración» o al añadir una entrada. Si se cerró el aviso, solo
        /// vuelve a salir si lo que falta ha cambiado.
        /// </summary>
        private void UpdateRenewalNotice()
        {
            ModernRenewal renewal = modernMenu.GetRenewal();
            if (renewal != RenewalNotice.Renewal) RenewalNotice.Show(renewal);
        }

        /// <summary>
        /// Al abrir ShellEd: actualiza el componente si hace falta y propone el certificado, una sola vez. Si es de una versión
        /// anterior, o quedan entradas por actualizar, lo avisa.
        /// </summary>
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
                RenewalNotice.Show(await Task.Run(modernMenu.GetRenewal));
                await Task.Run(modernMenu.UpdateComponent);
            }
            catch (Exception error)
            {
                StatusText = "No se pudo preparar el menú moderno: " + error.Message;
            }
        }
    }
}

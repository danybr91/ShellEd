using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace ShellEd
{
    /// <summary>Coordina la edición, navegación y vista previa del menú contextual.</summary>
    public partial class MainWindow : Window, INotifyPropertyChanged
    {
        private readonly Dictionary<MenuEditorMode, ObservableCollection<MenuEntry>> entriesByMode =
            new Dictionary<MenuEditorMode, ObservableCollection<MenuEntry>>();
        private readonly List<MenuEntry> navigationPath = new List<MenuEntry>();
        private readonly ObservableCollection<MenuEntry> previewMenuEntries = new ObservableCollection<MenuEntry>();
        private readonly UndoRedoService undoRedoService = new UndoRedoService();
        private readonly bool saveGlobally;
        private readonly Dictionary<string, object> selectedEntryValues = new Dictionary<string, object>();
        private MenuEditorMode currentMode;
        private MenuEditorMode extendedBaseMode = MenuEditorMode.Folder;
        private int previewRequestId;
        private string previewFolderPath = GetInitialPreviewFolder();
        private string folderPreviewPath = GetInitialPreviewFolder();
        private string desktopPreviewPath = GetDesktopPreviewFolder();
        private string previewFilePath;
        private string previewExtension = ".txt";
        private bool previewFileByExtension;
        private bool useSecondaryMenuType;
        private bool isDesktopContext;
        private bool showExtendedEntries = true;
        private bool showPreviewIcons;
        private bool isPreviewLoading;
        private bool isSelectingExecutable;
        private ObservableCollection<MenuEntry> currentEntries;
        private MenuEntry selectedEntry;
        private string statusText;

        public MainWindow()
        {
            saveGlobally = Program.IsAdministrator();
            previewFilePath = GetInitialPreviewFile(previewFolderPath);
            if (!String.IsNullOrWhiteSpace(previewFilePath))
            {
                previewExtension = System.IO.Path.GetExtension(previewFilePath);
            }
            InitializeComponent();
            undoRedoService.StateChanged += UndoRedoService_StateChanged;
            showPreviewIcons = AppSettingsStore.LoadShowPreviewIcons();
            DataContext = this;

            foreach (MenuEditorMode mode in Enum.GetValues(typeof(MenuEditorMode)))
            {
                try
                {
                    entriesByMode[mode] = new ObservableCollection<MenuEntry>(MenuRegistryStore.Load(mode));
                }
                catch (Exception error)
                {
                    entriesByMode[mode] = new ObservableCollection<MenuEntry>();
                    StatusText = "No se pudo leer el menú de " + ContextName(mode) + ": " + error.Message;
                }
            }

            SetContextTarget(MenuEditorMode.File);
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public ObservableCollection<MenuEntry> CurrentEntries
        {
            get { return currentEntries; }
            private set
            {
                if (currentEntries != null)
                {
                    currentEntries.CollectionChanged -= CurrentEntries_CollectionChanged;
                }

                currentEntries = value;
                if (currentEntries != null)
                {
                    currentEntries.CollectionChanged += CurrentEntries_CollectionChanged;
                }
                OnPropertyChanged();
                OnPropertyChanged(nameof(EmptyMessage));
                RefreshPreviewLocally();
            }
        }

        public ObservableCollection<MenuEntry> PreviewMenuEntries
        {
            get { return previewMenuEntries; }
        }

        public bool IsPreviewLoading
        {
            get { return isPreviewLoading; }
            private set
            {
                if (isPreviewLoading == value)
                {
                    return;
                }

                isPreviewLoading = value;
                OnPropertyChanged();
            }
        }

        public MenuEntry SelectedEntry
        {
            get { return selectedEntry; }
            set
            {
                if (selectedEntry != null)
                {
                    selectedEntry.PropertyChanged -= SelectedEntry_PropertyChanged;
                }

                undoRedoService.BreakMerge();
                selectedEntry = value;
                if (selectedEntry != null)
                {
                    selectedEntry.PropertyChanged += SelectedEntry_PropertyChanged;
                    TrackSelectedEntryValues(selectedEntry);
                }
                OnPropertyChanged();
                UpdateCommandValidationMessage();
                UpdateEntryVisibilityButtons();
                OnPropertyChanged(nameof(HasSelection));
                OnPropertyChanged(nameof(CanEditSelection));
                OnPropertyChanged(nameof(CanToggleExtendedEntry));
                OnPropertyChanged(nameof(SelectionDescription));
            }
        }

        public bool CanUndo
        {
            get { return undoRedoService.CanUndo; }
        }

        public bool CanRedo
        {
            get { return undoRedoService.CanRedo; }
        }

        public bool HasSelection
        {
            get { return SelectedEntry != null; }
        }

        public bool CanEditSelection
        {
            get { return SelectedEntry != null && !SelectedEntry.IsReadOnly && !SelectedEntry.IsSeparator; }
        }

        public bool CanToggleExtendedEntry
        {
            get { return CanEditSelection; }
        }

        public bool CanRequestElevation
        {
            get { return !Program.IsAdministrator(); }
        }

        public string AdministratorButtonText
        {
            get { return CanRequestElevation ? "Ejecutar como administrador" : "Administrador"; }
        }

        private string SaveTargetDescription
        {
            get { return saveGlobally ? "Registro global" : "Registro de este usuario"; }
        }

        public string AdministratorButtonToolTip
        {
            get
            {
                return CanRequestElevation
                    ? "Solicitar permiso de Windows para ejecutar ShellEd como administrador"
                    : "ShellEd ya se está ejecutando como administrador";
            }
        }

        private void SelectedEntry_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            MenuEntry entry = sender as MenuEntry;
            if (entry == null || (e.PropertyName != nameof(MenuEntry.Name)
                && e.PropertyName != nameof(MenuEntry.Kind)
                && e.PropertyName != nameof(MenuEntry.IsExtended)
                && e.PropertyName != nameof(MenuEntry.Executable)
                && e.PropertyName != nameof(MenuEntry.Parameters)
                && e.PropertyName != nameof(MenuEntry.Icon)))
            {
                return;
            }

            object previousValue = selectedEntryValues.TryGetValue(e.PropertyName, out object trackedValue)
                ? trackedValue
                : GetEntryPropertyValue(entry, e.PropertyName);
            bool previousIconWasCleared = entry.IsIconExplicitlyCleared;
            object currentValue = GetEntryPropertyValue(entry, e.PropertyName);
            selectedEntryValues[e.PropertyName] = currentValue;
            if (e.PropertyName == nameof(MenuEntry.Icon))
            {
                entry.IsIconExplicitlyCleared = String.IsNullOrWhiteSpace(entry.Icon);
            }
            bool currentIconWasCleared = entry.IsIconExplicitlyCleared;
            UpdateCommandValidationMessage();

            if (e.PropertyName == nameof(MenuEntry.IsExtended))
            {
                UpdateEntryVisibilityButtons();

                if (undoRedoService.IsApplying)
                {
                    return;
                }

                EntryPlacementSnapshot before = CaptureEntryPlacementSnapshot(entry, (bool)previousValue);
                if (navigationPath.Count == 0)
                {
                    MoveEntryClassification(entry);
                }
                else
                {
                    if (entry.IsExtended && currentMode != MenuEditorMode.Extended
                        && ReferenceEquals(SelectedEntry, entry))
                    {
                        SelectedEntry = null;
                    }
                    RefreshPreviewLocally();
                }
                EntryPlacementSnapshot after = CaptureEntryPlacementSnapshot(entry, entry.IsExtended);
                undoRedoService.Record(
                    () => RestoreEntryPlacementSnapshot(entry, before),
                    () => RestoreEntryPlacementSnapshot(entry, after));
                StatusText = entry.IsExtended
                    ? "La vista previa la mostrará solo en el menú extendido. Guarda para aplicar el cambio al " + SaveTargetDescription + "."
                    : "La vista previa la mostrará en el menú normal. Guarda para aplicar el cambio al " + SaveTargetDescription + ".";
                return;
            }

            if (!undoRedoService.IsApplying && !isSelectingExecutable && !Equals(previousValue, currentValue))
            {
                string mergeKey = entry.GetHashCode() + ":" + e.PropertyName;
                undoRedoService.Record(
                    () =>
                    {
                        SetEntryPropertyValue(entry, e.PropertyName, previousValue);
                        if (e.PropertyName == nameof(MenuEntry.Icon))
                        {
                            entry.IsIconExplicitlyCleared = previousIconWasCleared;
                        }
                    },
                    () =>
                    {
                        SetEntryPropertyValue(entry, e.PropertyName, currentValue);
                        if (e.PropertyName == nameof(MenuEntry.Icon))
                        {
                            entry.IsIconExplicitlyCleared = currentIconWasCleared;
                        }
                    },
                    mergeKey);
            }

            SynchronizeSharedEntry(entry, entry);
            if (e.PropertyName == nameof(MenuEntry.Kind) || e.PropertyName == nameof(MenuEntry.Icon)
                || e.PropertyName == nameof(MenuEntry.Executable))
            {
                entry.DisplayIcon = null;
                ShellDisplayResolver.LoadIconAsync(entry);
            }
            RefreshPreviewLocally();
            StatusText = "Cambios en la simulación. Guarda para aplicar el cambio.";
        }

        private void UndoRedoService_StateChanged(object sender, EventArgs e)
        {
            OnPropertyChanged(nameof(CanUndo));
            OnPropertyChanged(nameof(CanRedo));
        }

        private void UpdateEntryVisibilityButtons()
        {
            if (NormalEntryRadio == null || ExtendedEntryRadio == null)
            {
                return;
            }

            NormalEntryRadio.IsChecked = SelectedEntry != null && !SelectedEntry.IsExtended;
            ExtendedEntryRadio.IsChecked = SelectedEntry != null && SelectedEntry.IsExtended;
        }

        private void UpdateCommandValidationMessage()
        {
            if (SelectedEntry == null || SelectedEntry.Kind != MenuEntryKind.Command)
            {
                CommandValidationPanel.Visibility = Visibility.Collapsed;
                return;
            }

            string error = CommandValidationService.GetWarning(SelectedEntry);
            bool isValid = error == null;
            CommandValidationPanel.Background = isValid
                ? new SolidColorBrush(Color.FromRgb(234, 247, 238))
                : new SolidColorBrush(Color.FromRgb(255, 247, 230));
            CommandValidationPanel.BorderBrush = isValid
                ? new SolidColorBrush(Color.FromRgb(169, 214, 181))
                : new SolidColorBrush(Color.FromRgb(240, 181, 90));
            CommandValidationIcon.Background = isValid
                ? new SolidColorBrush(Color.FromRgb(45, 125, 70))
                : new SolidColorBrush(Color.FromRgb(181, 71, 8));
            CommandValidationSymbol.Text = isValid ? "✓" : "!";
            CommandValidationText.Foreground = isValid
                ? new SolidColorBrush(Color.FromRgb(37, 92, 53))
                : new SolidColorBrush(Color.FromRgb(122, 46, 14));
            CommandValidationText.Text = isValid
                ? "No se detectan problemas en la ruta ni en los parámetros."
                : error;
            CommandValidationPanel.Visibility = Visibility.Visible;
        }

        private void EntryVisibilityMode_Click(object sender, RoutedEventArgs e)
        {
            RadioButton radioButton = sender as RadioButton;
            if (!CanToggleExtendedEntry || radioButton == null || SelectedEntry == null)
            {
                return;
            }

            bool isExtended = String.Equals(radioButton.Tag as string, "Extended", StringComparison.Ordinal);
            if (SelectedEntry.IsExtended != isExtended)
            {
                SelectedEntry.IsExtended = isExtended;
            }
        }

        private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
            {
                return;
            }

            if (e.Key == Key.Z)
            {
                UndoLastChange();
                e.Handled = true;
            }
            else if (e.Key == Key.Y)
            {
                RedoLastChange();
                e.Handled = true;
            }
        }

        private void Undo_Click(object sender, RoutedEventArgs e)
        {
            UndoLastChange();
        }

        private void Redo_Click(object sender, RoutedEventArgs e)
        {
            RedoLastChange();
        }

        private void UndoLastChange()
        {
            undoRedoService.BreakMerge();
            if (undoRedoService.Undo())
            {
                StatusText = "Se deshizo el último cambio.";
            }
        }

        private void RedoLastChange()
        {
            undoRedoService.BreakMerge();
            if (undoRedoService.Redo())
            {
                StatusText = "Se rehizo el último cambio.";
            }
        }

        private void EditorTextBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            undoRedoService.BreakMerge();
        }

        private void MoveEntryClassification(MenuEntry entry)
        {
            MenuEditorMode baseMode = currentMode == MenuEditorMode.Extended ? extendedBaseMode : currentMode;
            if (entry.RegistryMetadata == null && String.IsNullOrEmpty(entry.NewEntryScope))
            {
                entry.NewEntryScope = GetDefaultScope(baseMode);
            }

            List<MenuEditorMode> normalModes = GetEntryModes(entry, baseMode);
            foreach (ObservableCollection<MenuEntry> entries in entriesByMode.Values)
            {
                RemoveEntry(entries, entry);
            }

            if (entry.IsExtended)
            {
                entriesByMode[MenuEditorMode.Extended].Add(entry);
            }
            else
            {
                foreach (MenuEditorMode mode in normalModes)
                {
                    entriesByMode[mode].Add(entry);
                }
            }

            if (entry.IsExtended && currentMode != MenuEditorMode.Extended
                && ReferenceEquals(SelectedEntry, entry))
            {
                SelectedEntry = null;
            }
            RefreshModeEntries();
        }

        private static List<MenuEditorMode> GetEntryModes(MenuEntry entry, MenuEditorMode fallbackMode)
        {
            List<MenuEditorMode> modes = new List<MenuEditorMode>();
            IEnumerable<string> scopes = entry.RegistryMetadata?.Locations.Select(location => location.ScopePath)
                ?? (String.IsNullOrEmpty(entry.NewEntryScope) ? Enumerable.Empty<string>() : new[] { entry.NewEntryScope });

            foreach (string scope in scopes)
            {
                if (scope.StartsWith(@"AllFileSystemObjects\", StringComparison.OrdinalIgnoreCase))
                {
                    AddMode(modes, MenuEditorMode.File);
                    AddMode(modes, MenuEditorMode.Folder);
                }
                else if (scope.StartsWith(@"*\shell", StringComparison.OrdinalIgnoreCase))
                {
                    AddMode(modes, MenuEditorMode.File);
                }
                else if (scope.StartsWith(@"Directory\Background\shell", StringComparison.OrdinalIgnoreCase))
                {
                    AddMode(modes, MenuEditorMode.Background);
                }
                else if (scope.StartsWith(@"Directory\shell", StringComparison.OrdinalIgnoreCase)
                    || scope.StartsWith(@"Folder\shell", StringComparison.OrdinalIgnoreCase))
                {
                    AddMode(modes, MenuEditorMode.Folder);
                }
            }

            if (modes.Count == 0)
            {
                AddMode(modes, fallbackMode);
            }

            return modes;
        }

        private static void AddMode(ICollection<MenuEditorMode> modes, MenuEditorMode mode)
        {
            if (!modes.Contains(mode))
            {
                modes.Add(mode);
            }
        }

        private static void RemoveEntry(ObservableCollection<MenuEntry> entries, MenuEntry entry)
        {
            string identity = entry.RegistryMetadata?.Locations.FirstOrDefault()?.Identity;
            for (int index = entries.Count - 1; index >= 0; index--)
            {
                MenuEntry candidate = entries[index];
                bool matches = ReferenceEquals(candidate, entry) || (identity != null
                    && candidate.RegistryMetadata?.Locations.Any(location =>
                        String.Equals(location.Identity, identity, StringComparison.OrdinalIgnoreCase)) == true);
                if (matches)
                {
                    entries.RemoveAt(index);
                }
            }
        }

        private void TrackSelectedEntryValues(MenuEntry entry)
        {
            selectedEntryValues.Clear();
            if (entry == null)
            {
                return;
            }

            foreach (string propertyName in new[]
                {
                    nameof(MenuEntry.Name), nameof(MenuEntry.Kind), nameof(MenuEntry.IsExtended),
                    nameof(MenuEntry.Executable), nameof(MenuEntry.Parameters), nameof(MenuEntry.Icon)
                })
            {
                selectedEntryValues[propertyName] = GetEntryPropertyValue(entry, propertyName);
            }
        }

        private static object GetEntryPropertyValue(MenuEntry entry, string propertyName)
        {
            switch (propertyName)
            {
                case nameof(MenuEntry.Name):
                    return entry.Name;
                case nameof(MenuEntry.Kind):
                    return entry.Kind;
                case nameof(MenuEntry.IsExtended):
                    return entry.IsExtended;
                case nameof(MenuEntry.Executable):
                    return entry.Executable;
                case nameof(MenuEntry.Parameters):
                    return entry.Parameters;
                case nameof(MenuEntry.Icon):
                    return entry.Icon;
                default:
                    return null;
            }
        }

        private static void SetEntryPropertyValue(MenuEntry entry, string propertyName, object value)
        {
            switch (propertyName)
            {
                case nameof(MenuEntry.Name):
                    entry.Name = (string)value;
                    break;
                case nameof(MenuEntry.Kind):
                    entry.Kind = (MenuEntryKind)value;
                    break;
                case nameof(MenuEntry.IsExtended):
                    entry.IsExtended = (bool)value;
                    break;
                case nameof(MenuEntry.Executable):
                    entry.Executable = (string)value;
                    break;
                case nameof(MenuEntry.Parameters):
                    entry.Parameters = (string)value;
                    break;
                case nameof(MenuEntry.Icon):
                    entry.Icon = (string)value;
                    break;
            }
        }

        private EntryPlacementSnapshot CaptureEntryPlacementSnapshot(MenuEntry entry, bool isExtended)
        {
            EntryPlacementSnapshot snapshot = new EntryPlacementSnapshot { IsExtended = isExtended };
            string identity = GetSynchronizedEntryIdentity(entry);
            HashSet<ObservableCollection<MenuEntry>> visited = new HashSet<ObservableCollection<MenuEntry>>();
            foreach (ObservableCollection<MenuEntry> entries in entriesByMode.Values)
            {
                CaptureEntryPlacements(entries, entry, identity, snapshot.Placements, visited);
            }
            return snapshot;
        }

        private void CaptureEntryPlacements(ObservableCollection<MenuEntry> entries, MenuEntry target,
            string identity, IList<EntryPlacement> placements, ISet<ObservableCollection<MenuEntry>> visited)
        {
            if (!visited.Add(entries))
            {
                return;
            }

            for (int index = 0; index < entries.Count; index++)
            {
                MenuEntry entry = entries[index];
                if (MatchesSynchronizedEntry(entry, target, identity))
                {
                    placements.Add(new EntryPlacement { Collection = entries, Entry = entry, Index = index });
                }
                else
                {
                    CaptureEntryPlacements(entry.Children, target, identity, placements, visited);
                }
            }
        }

        private void RestoreEntryPlacementSnapshot(MenuEntry entry, EntryPlacementSnapshot snapshot)
        {
            entry.IsExtended = snapshot.IsExtended;
            RestoreEntryPlacements(entry, snapshot.Placements);
            RefreshModeEntries();
            RefreshPreviewLocally();
        }

        private void RestoreReplacementPlacement(MenuEntry entry, MenuEntry replacedEntry,
            EntryPlacementSnapshot snapshot)
        {
            RemoveSynchronizedEntry(entry, GetSynchronizedEntryIdentity(entry));
            RemoveSynchronizedEntry(replacedEntry, GetSynchronizedEntryIdentity(replacedEntry));
            RestoreEntryPlacementSnapshot(entry, snapshot);
        }

        private void RemoveSynchronizedEntry(MenuEntry entry, string identity)
        {
            HashSet<ObservableCollection<MenuEntry>> visited = new HashSet<ObservableCollection<MenuEntry>>();
            foreach (ObservableCollection<MenuEntry> entries in entriesByMode.Values)
            {
                RemoveSynchronizedEntry(entries, entry, identity, visited);
            }
        }

        private void RestoreEntryPlacements(MenuEntry entry, IList<EntryPlacement> placements)
        {
            string identity = GetSynchronizedEntryIdentity(entry);
            HashSet<ObservableCollection<MenuEntry>> visited = new HashSet<ObservableCollection<MenuEntry>>();
            foreach (ObservableCollection<MenuEntry> entries in entriesByMode.Values)
            {
                RemoveSynchronizedEntry(entries, entry, identity, visited);
            }

            foreach (EntryPlacement placement in placements.OrderBy(item => item.Index))
            {
                if (!placement.Collection.Contains(placement.Entry))
                {
                    int index = Math.Max(0, Math.Min(placement.Index, placement.Collection.Count));
                    placement.Collection.Insert(index, placement.Entry);
                }
            }
        }

        private void RemoveSynchronizedEntry(ObservableCollection<MenuEntry> entries, MenuEntry target,
            string identity, ISet<ObservableCollection<MenuEntry>> visited)
        {
            if (!visited.Add(entries))
            {
                return;
            }

            for (int index = entries.Count - 1; index >= 0; index--)
            {
                MenuEntry entry = entries[index];
                if (MatchesSynchronizedEntry(entry, target, identity))
                {
                    entries.RemoveAt(index);
                }
                else
                {
                    RemoveSynchronizedEntry(entry.Children, target, identity, visited);
                }
            }
        }

        private static string GetSynchronizedEntryIdentity(MenuEntry entry)
        {
            return entry.RegistryMetadata?.Locations.FirstOrDefault(location =>
                location.ScopePath.StartsWith("AllFileSystemObjects\\", StringComparison.OrdinalIgnoreCase))?.Identity;
        }

        private static bool MatchesSynchronizedEntry(MenuEntry candidate, MenuEntry target, string identity)
        {
            return ReferenceEquals(candidate, target) || (identity != null
                && candidate.RegistryMetadata?.Locations.Any(location =>
                    String.Equals(location.Identity, identity, StringComparison.OrdinalIgnoreCase)) == true);
        }

        private static List<OriginalChildrenSnapshot> CaptureOriginalChildren(MenuEntry parent)
        {
            return (parent.RegistryMetadata?.Locations ?? new List<MenuEntryRegistryLocation>())
                .Select(location => new OriginalChildrenSnapshot
                {
                    Location = location,
                    Children = location.OriginalChildren == null ? null : new List<string>(location.OriginalChildren)
                })
                .ToList();
        }

        private static void RestoreOriginalChildren(IEnumerable<OriginalChildrenSnapshot> snapshot)
        {
            foreach (OriginalChildrenSnapshot location in snapshot)
            {
                location.Location.OriginalChildren = location.Children == null
                    ? null
                    : new List<string>(location.Children);
            }
        }

        public string SelectionDescription
        {
            get
            {
                if (SelectedEntry == null)
                {
                    return "Selecciona o crea una entrada para editarla";
                }

                if (SelectedEntry.IsReadOnly)
                {
                    return "Entrada de solo lectura. La proporciona Windows o una extensión; no se pueden editar sus ajustes.";
                }

                return "Los separadores del menú son de solo lectura.";
            }
        }

        public bool IsExtendedMode
        {
            get { return currentMode == MenuEditorMode.Extended; }
        }

        public bool IsFilePreviewTarget
        {
            get { return navigationPath.Count == 0 && extendedBaseMode == MenuEditorMode.File; }
        }

        public bool IsFolderPreviewTarget
        {
            get
            {
                return navigationPath.Count == 0
                    && (extendedBaseMode == MenuEditorMode.Folder || extendedBaseMode == MenuEditorMode.Background);
            }
        }

        public bool IsFolderContextPreviewTarget
        {
            get { return IsFolderPreviewTarget && !isDesktopContext; }
        }

        public string PreviewFilePath
        {
            get { return previewFilePath; }
        }

        public string PreviewExtension
        {
            get { return previewExtension; }
            set
            {
                if (previewExtension == value)
                {
                    return;
                }

                previewExtension = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(PreviewHeading));
            }
        }

        public bool IsExtensionFilePreview
        {
            get { return previewFileByExtension; }
        }

        public bool ShowExtendedEntries
        {
            get { return showExtendedEntries; }
        }

        public bool ShowPreviewIcons
        {
            get { return showPreviewIcons; }
            private set
            {
                showPreviewIcons = value;
                OnPropertyChanged();
            }
        }

        public string ContextDescription
        {
            get
            {
                if (currentMode == MenuEditorMode.Extended)
                {
                    return "Mayús combina el menú normal y las entradas extendidas de "
                        + CurrentContextName(extendedBaseMode).ToLowerInvariant() + ".";
                }

                if (currentMode == MenuEditorMode.File)
                {
                    return "Archivo genérico, sin filtro por extensión. La vista previa no ejecuta comandos.";
                }

                return currentMode == MenuEditorMode.Folder
                    ? "Entradas del elemento carpeta; la vista previa muestra el menú resultante."
                    : "Menú real de Windows Shell para el fondo de la carpeta seleccionada.";
            }
        }

        public string PreviewHeading
        {
            get
            {
                if (currentMode == MenuEditorMode.Extended && extendedBaseMode == MenuEditorMode.File)
                {
                    return "Menú de archivo · "
                        + (previewFileByExtension ? "Extensión " + previewExtension : "General");
                }

                return currentMode == MenuEditorMode.Extended
                    ? "Menú de " + CurrentContextName(extendedBaseMode).ToLowerInvariant() + " · Mayús"
                    : "Menú de " + ContextName(currentMode).ToLowerInvariant();
            }
        }

        public string Breadcrumb
        {
            get
            {
                string path = String.Join("  ›  ", navigationPath.Select(entry => entry.Name));
                return String.IsNullOrEmpty(path) ? "Explorador de archivos" : "Explorador de archivos  ›  " + path;
            }
        }

        public string EmptyMessage
        {
            get { return CurrentEntries == null || CurrentEntries.Count == 0 ? "No hay entradas estáticas en este nivel. Usa «Añadir entrada» o «Añadir menú»." : String.Empty; }
        }

        public string StatusText
        {
            get { return statusText; }
            private set
            {
                statusText = value;
                OnPropertyChanged();
            }
        }

        private void ContextMode_Click(object sender, RoutedEventArgs e)
        {
            string value = (sender as RadioButton)?.Tag as string;
            if (Enum.TryParse(value, out MenuEditorMode mode) && mode != MenuEditorMode.Extended)
            {
                bool? secondaryMenuType = null;
                if (ReferenceEquals(sender, FolderItemContextRadio))
                {
                    secondaryMenuType = false;
                }
                else if (ReferenceEquals(sender, BackgroundContextRadio))
                {
                    secondaryMenuType = true;
                }

                SetContextTarget(mode, false, secondaryMenuType);
            }
        }

        private void DesktopContext_Click(object sender, RoutedEventArgs e)
        {
            SetContextTarget(MenuEditorMode.Background, true);
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            RefreshPreviewMenu();
        }

        private void RefreshPreview_Click(object sender, RoutedEventArgs e)
        {
            RefreshPreviewMenu();
        }

        private void ExtendedPreview_Click(object sender, RoutedEventArgs e)
        {
            ToggleButton toggleButton = sender as ToggleButton;
            if (toggleButton == null)
            {
                return;
            }

            showExtendedEntries = toggleButton.IsChecked == true;
            OnPropertyChanged(nameof(ShowExtendedEntries));
            RefreshPreviewMenu();
        }

        private void MainWindow_Closed(object sender, EventArgs e)
        {
            ++previewRequestId;
        }

        private void RunAsAdministrator_Click(object sender, RoutedEventArgs e)
        {
            if (!CanRequestElevation)
            {
                return;
            }

            if (undoRedoService.CanUndo)
            {
                MessageBoxResult result = MessageBox.Show(this,
                    "Al reiniciar ShellEd como administrador se perderán los cambios sin guardar. ¿Quieres continuar?",
                    "Ejecutar como administrador", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (result != MessageBoxResult.Yes)
                {
                    return;
                }
            }

            try
            {
                Process process = StartElevatedApplication();
                if (process != null)
                {
                    Close();
                }
            }
            catch (Win32Exception error) when (error.NativeErrorCode == 1223)
            {
                // UAC was cancelled; keep the current window open.
            }
            catch (Exception error)
            {
                MessageBox.Show(this, "No se pudo ejecutar ShellEd como administrador.\n\n" + error.Message,
                    "Error al elevar permisos", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static Process StartElevatedApplication()
        {
            string processPath = Environment.ProcessPath;
            if (String.IsNullOrWhiteSpace(processPath))
            {
                throw new InvalidOperationException("No se pudo determinar el ejecutable de ShellEd.");
            }

            string processName = Path.GetFileNameWithoutExtension(processPath);
            string assemblyPath = Assembly.GetEntryAssembly()?.Location;
            ProcessStartInfo startInfo;

            if (String.Equals(processName, "dotnet", StringComparison.OrdinalIgnoreCase))
            {
                if (String.IsNullOrWhiteSpace(assemblyPath))
                {
                    throw new InvalidOperationException("No se pudo determinar el ensamblado de ShellEd.");
                }

                startInfo = new ProcessStartInfo(processPath, "\"" + assemblyPath + "\"");
            }
            else
            {
                startInfo = new ProcessStartInfo(processPath);
            }

            startInfo.UseShellExecute = true;
            startInfo.Verb = "runas";
            startInfo.WorkingDirectory = AppContext.BaseDirectory;
            return Process.Start(startInfo);
        }

        private void SetContextTarget(MenuEditorMode target, bool desktopContext = false,
            bool? secondaryMenuType = null)
        {
            bool nextSecondaryMenuType = secondaryMenuType ?? useSecondaryMenuType;
            if (!desktopContext)
            {
                if (target != MenuEditorMode.File)
                {
                    target = nextSecondaryMenuType ? MenuEditorMode.Background : MenuEditorMode.Folder;
                }
            }

            if (target == extendedBaseMode && desktopContext == isDesktopContext)
            {
                ApplySecondaryMenuType(nextSecondaryMenuType, !desktopContext && target == MenuEditorMode.File);
                UpdateContextSelectorState(extendedBaseMode, isDesktopContext);
                return;
            }

            if (!ConfirmMenuChange(target, desktopContext))
            {
                UpdateContextSelectorState(extendedBaseMode, isDesktopContext);
                return;
            }

            ApplySecondaryMenuType(nextSecondaryMenuType, !desktopContext && target == MenuEditorMode.File);

            if (isDesktopContext && !desktopContext)
            {
                previewFolderPath = folderPreviewPath;
            }
            else if (!isDesktopContext && desktopContext)
            {
                folderPreviewPath = previewFolderPath;
                previewFolderPath = desktopPreviewPath;
            }

            isDesktopContext = desktopContext;
            extendedBaseMode = target;
            UpdateContextSelectorState(target, desktopContext);
            SetMode(MenuEditorMode.Extended);
        }

        private void ApplySecondaryMenuType(bool secondaryMenuType, bool applyToFilePreview)
        {
            useSecondaryMenuType = secondaryMenuType;
            if (applyToFilePreview && previewFileByExtension != secondaryMenuType)
            {
                previewFileByExtension = secondaryMenuType;
                OnPropertyChanged(nameof(IsExtensionFilePreview));
                OnPropertyChanged(nameof(PreviewHeading));
            }
        }

        private bool ConfirmMenuChange(MenuEditorMode target, bool desktopContext)
        {
            if (!IsLoaded || !undoRedoService.CanUndo)
            {
                return true;
            }

            string currentMenu = CurrentContextName(extendedBaseMode);
            string targetMenu = desktopContext && target == MenuEditorMode.Background
                ? "Escritorio"
                : ContextName(target);
            MessageBoxResult result = MessageBox.Show(this,
                "Hay cambios sin guardar en «" + currentMenu +
                "». ¿Quieres guardarlos antes de cambiar a «" + targetMenu +
                "»? Si eliges No, continuarás sin escribirlos todavía; puedes guardarlos después.",
                "Cambios sin guardar", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);

            if (result == MessageBoxResult.Yes)
            {
                return SaveChanges();
            }

            return result == MessageBoxResult.No;
        }

        private void UpdateContextSelectorState(MenuEditorMode target, bool desktopContext)
        {
            FileContextRadio.IsChecked = target == MenuEditorMode.File;
            FolderContextRadio.IsChecked = !desktopContext
                && (target == MenuEditorMode.Folder || target == MenuEditorMode.Background);
            DesktopContextRadio.IsChecked = desktopContext;
            GeneralFileContextRadio.IsChecked = !useSecondaryMenuType;
            ExtensionFileContextRadio.IsChecked = useSecondaryMenuType;
            FolderItemContextRadio.IsChecked = !desktopContext && !useSecondaryMenuType;
            BackgroundContextRadio.IsChecked = !desktopContext && useSecondaryMenuType;
        }

        private void SetMode(MenuEditorMode mode)
        {
            currentMode = mode;
            navigationPath.Clear();
            SelectedEntry = null;
            CurrentEntries = CreateModeEntries(mode);
            OnPropertyChanged(nameof(ContextDescription));
            OnPropertyChanged(nameof(IsExtendedMode));
            OnPropertyChanged(nameof(PreviewHeading));
            OnPropertyChanged(nameof(IsFilePreviewTarget));
            OnPropertyChanged(nameof(IsFolderPreviewTarget));
            OnPropertyChanged(nameof(IsFolderContextPreviewTarget));
            OnPropertyChanged(nameof(PreviewFolderPath));
            OnPropertyChanged(nameof(PreviewFolderName));
            OnPropertyChanged(nameof(Breadcrumb));
            StatusText = String.Empty;
            RefreshPreviewMenu();
        }

        private ObservableCollection<MenuEntry> CreateModeEntries(MenuEditorMode mode)
        {
            if (mode == MenuEditorMode.Extended)
            {
                IEnumerable<MenuEntry> extended = entriesByMode[MenuEditorMode.Extended]
                    .Where(entry => entry.IsExtended && IsInExtendedTarget(entry, extendedBaseMode));
                IEnumerable<MenuEntry> normal = entriesByMode[extendedBaseMode].Where(entry => !entry.IsExtended);
                return new ObservableCollection<MenuEntry>(normal.Concat(extended));
            }

            return entriesByMode[mode];
        }

        private ObservableCollection<MenuEntry> GetEditableEntries(MenuEntry entry = null)
        {
            if (currentMode != MenuEditorMode.Extended || navigationPath.Count > 0)
            {
                return CurrentEntries;
            }

            bool isExtended = entry == null || entry.IsExtended;
            return entriesByMode[isExtended ? MenuEditorMode.Extended : extendedBaseMode];
        }

        private void RefreshModeEntries()
        {
            if (currentMode == MenuEditorMode.Extended && navigationPath.Count == 0)
            {
                CurrentEntries = CreateModeEntries(currentMode);
            }
        }

        private bool IsInExtendedTarget(MenuEntry entry, MenuEditorMode target)
        {
            string scope = entry.RegistryMetadata?.Locations.FirstOrDefault()?.ScopePath ?? entry.NewEntryScope;
            if (scope == null)
            {
                return target == MenuEditorMode.Folder;
            }

            switch (target)
            {
                case MenuEditorMode.File:
                    return scope.Equals(@"*\shell", StringComparison.OrdinalIgnoreCase)
                        || scope.Equals(@"AllFileSystemObjects\shell", StringComparison.OrdinalIgnoreCase);
                case MenuEditorMode.Background:
                    return scope.Equals(@"Directory\Background\shell", StringComparison.OrdinalIgnoreCase);
                default:
                    return scope.Equals(@"Directory\shell", StringComparison.OrdinalIgnoreCase)
                        || scope.Equals(@"Folder\shell", StringComparison.OrdinalIgnoreCase)
                        || scope.Equals(@"AllFileSystemObjects\shell", StringComparison.OrdinalIgnoreCase);
            }
        }

        private async void RefreshPreviewMenu()
        {
            MenuEntry previousSelection = SelectedEntry;
            previewMenuEntries.Clear();
            if (CurrentEntries == null || !IsLoaded)
            {
                ++previewRequestId;
                IsPreviewLoading = false;
                return;
            }

            MenuEditorMode target = currentMode == MenuEditorMode.Extended ? extendedBaseMode : currentMode;
            if (navigationPath.Count == 0)
            {
                int requestId = ++previewRequestId;
                bool includeExtended = currentMode == MenuEditorMode.Extended && showExtendedEntries;
                IsPreviewLoading = true;
                try
                {
                    IntPtr owner = new WindowInteropHelper(this).EnsureHandle();
                    IList<MenuEntry> shellEntries;
                    if (target == MenuEditorMode.Background)
                    {
                        shellEntries = await ShellContextMenuReader.ReadFolderBackgroundAsync(
                            previewFolderPath, owner, includeExtended, isDesktopContext);
                    }
                    else if (target == MenuEditorMode.Folder)
                    {
                        shellEntries = await ShellContextMenuReader.ReadFolderAsync(
                            previewFolderPath, owner, includeExtended);
                    }
                    else if (previewFileByExtension)
                    {
                        if (!TryNormalizePreviewExtension(PreviewExtension, out string extension))
                        {
                            throw new InvalidOperationException("Escribe una extensión válida, por ejemplo .txt.");
                        }

                        string sampleFilePath = FindPreviewFileForExtension(extension);
                        shellEntries = await ShellContextMenuReader.ReadFileByExtensionAsync(
                            extension, sampleFilePath, owner, includeExtended);
                    }
                    else
                    {
                        string filePath = GetGeneralPreviewFile();
                        if (String.IsNullOrWhiteSpace(filePath) || !System.IO.File.Exists(filePath))
                        {
                            throw new InvalidOperationException("No se encontró el archivo genérico para consultar el menú.");
                        }

                        shellEntries = await ShellContextMenuReader.ReadFileAsync(
                            filePath, owner, includeExtended);
                    }

                    if (requestId == previewRequestId && IsLoaded && navigationPath.Count == 0)
                    {
                        foreach (MenuEntry entry in MenuPreviewComposer.Compose(shellEntries,
                            CurrentEntries.Where(IsPreviewEntryVisible).ToList()))
                        {
                            previewMenuEntries.Add(entry);
                        }
                        RestorePreviewSelection(previousSelection);
                    }
                }
                catch (Exception error)
                {
                    if (requestId == previewRequestId && IsLoaded && navigationPath.Count == 0)
                    {
                        StatusText = "No se pudo leer el menú de Windows: " + error.Message;
                    }
                }
                finally
                {
                    if (requestId == previewRequestId && navigationPath.Count == 0)
                    {
                        IsPreviewLoading = false;
                    }
                }
                return;
            }

            ++previewRequestId;
            IsPreviewLoading = false;
            foreach (MenuEntry entry in CurrentEntries)
            {
                if (!IsPreviewEntryVisible(entry))
                {
                    continue;
                }
                previewMenuEntries.Add(entry);
            }
            RestorePreviewSelection(previousSelection);
        }

        private void RefreshPreviewLocally()
        {
            if (CurrentEntries == null || !IsLoaded)
            {
                return;
            }

            MenuEntry previousSelection = SelectedEntry;
            List<MenuEntry> editableEntries = GetPreviewEditableEntries();
            if (navigationPath.Count > 0)
            {
                IsPreviewLoading = false;
                previewMenuEntries.Clear();
                foreach (MenuEntry entry in editableEntries)
                {
                    previewMenuEntries.Add(entry);
                }
                RestorePreviewSelection(previousSelection);
                return;
            }

            HashSet<MenuEntry> currentEntries = new HashSet<MenuEntry>(editableEntries);
            for (int index = previewMenuEntries.Count - 1; index >= 0; index--)
            {
                MenuEntry entry = previewMenuEntries[index];
                if (!entry.IsReadOnly && !entry.IsSeparator
                    && (!currentEntries.Contains(entry) || !IsPreviewEntryVisible(entry)))
                {
                    previewMenuEntries.RemoveAt(index);
                }
            }

            foreach (MenuEntry entry in editableEntries)
            {
                if (previewMenuEntries.Contains(entry))
                {
                    continue;
                }

                previewMenuEntries.Insert(FindEditablePreviewInsertionIndex(entry, editableEntries), entry);
            }

            NormalizePreviewSeparators();
            RestorePreviewSelection(previousSelection);
        }

        private List<MenuEntry> GetPreviewEditableEntries()
        {
            IEnumerable<MenuEntry> entries = CurrentEntries;
            if (navigationPath.Count == 0 && currentMode == MenuEditorMode.Extended)
            {
                entries = CreateModeEntries(currentMode);
            }

            return entries.Where(IsPreviewEntryVisible).ToList();
        }

        private int FindEditablePreviewInsertionIndex(MenuEntry entry, IList<MenuEntry> editableEntries)
        {
            int entryIndex = editableEntries.IndexOf(entry);
            for (int index = entryIndex - 1; index >= 0; index--)
            {
                int previewIndex = previewMenuEntries.IndexOf(editableEntries[index]);
                if (previewIndex >= 0)
                {
                    return previewIndex + 1;
                }
            }

            for (int index = entryIndex + 1; index < editableEntries.Count; index++)
            {
                int previewIndex = previewMenuEntries.IndexOf(editableEntries[index]);
                if (previewIndex >= 0)
                {
                    return previewIndex;
                }
            }

            return previewMenuEntries.Count;
        }

        private void RefreshPreviewOrderLocally(ObservableCollection<MenuEntry> collection)
        {
            if (CurrentEntries == null || !IsLoaded)
            {
                return;
            }

            List<MenuEntry> orderedEntries = collection
                .Where(entry => IsPreviewEntryVisible(entry) && previewMenuEntries.Contains(entry))
                .ToList();
            HashSet<MenuEntry> reorderedEntries = new HashSet<MenuEntry>(orderedEntries);
            List<int> editableSlots = previewMenuEntries.Select((entry, index) => new { entry, index })
                .Where(item => reorderedEntries.Contains(item.entry))
                .Select(item => item.index)
                .ToList();
            for (int index = 0; index < editableSlots.Count; index++)
            {
                if (!ReferenceEquals(previewMenuEntries[editableSlots[index]], orderedEntries[index]))
                {
                    previewMenuEntries[editableSlots[index]] = orderedEntries[index];
                }
            }

            NormalizePreviewSeparators();
            RestorePreviewSelection(SelectedEntry);
        }

        private void NormalizePreviewSeparators()
        {
            for (int index = previewMenuEntries.Count - 1; index >= 0; index--)
            {
                if (!previewMenuEntries[index].IsSeparator)
                {
                    continue;
                }

                if (index == 0 || index == previewMenuEntries.Count - 1
                    || previewMenuEntries[index - 1].IsSeparator)
                {
                    previewMenuEntries.RemoveAt(index);
                }
            }
        }

        private bool IsPreviewEntryVisible(MenuEntry entry)
        {
            bool includeExtended = currentMode == MenuEditorMode.Extended && showExtendedEntries;
            return entry != null && (includeExtended || !entry.IsExtended);
        }

        private static void MoveVisibleEntry(ObservableCollection<MenuEntry> collection,
            MenuEntry source, int destinationVisibleIndex, IList<MenuEntry> visibleEntries)
        {
            int sourceVisibleIndex = visibleEntries.IndexOf(source);
            if (sourceVisibleIndex < 0 || destinationVisibleIndex < 0
                || destinationVisibleIndex >= visibleEntries.Count || sourceVisibleIndex == destinationVisibleIndex)
            {
                return;
            }

            List<MenuEntry> reordered = visibleEntries.ToList();
            reordered.RemoveAt(sourceVisibleIndex);
            reordered.Insert(destinationVisibleIndex, source);
            List<int> visibleSlots = collection.Select((entry, index) => new { entry, index })
                .Where(item => visibleEntries.Contains(item.entry))
                .Select(item => item.index)
                .ToList();
            for (int index = 0; index < visibleSlots.Count; index++)
            {
                if (!ReferenceEquals(collection[visibleSlots[index]], reordered[index]))
                {
                    collection[visibleSlots[index]] = reordered[index];
                }
            }
        }

        private static List<MenuEntry> CaptureCollectionOrder(ObservableCollection<MenuEntry> collection)
        {
            return collection.ToList();
        }

        private void RestoreCollectionOrder(ObservableCollection<MenuEntry> collection, IList<MenuEntry> order)
        {
            for (int index = 0; index < order.Count; index++)
            {
                int currentIndex = collection.IndexOf(order[index]);
                if (currentIndex >= 0 && currentIndex != index)
                {
                    collection.Move(currentIndex, index);
                }
            }

            RefreshModeEntries();
            RefreshPreviewOrderLocally(collection);
        }

        private static string GetInitialPreviewFolder()
        {
            string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            return System.IO.Directory.Exists(documents)
                ? documents
                : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        }

        private static string GetDesktopPreviewFolder()
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            return System.IO.Directory.Exists(desktop) ? desktop : GetInitialPreviewFolder();
        }

        private static string GetInitialPreviewFile(string folderPath)
        {
            try
            {
                return System.IO.Directory.EnumerateFiles(folderPath)
                    .FirstOrDefault(path => !String.IsNullOrWhiteSpace(System.IO.Path.GetExtension(path)));
            }
            catch
            {
                return null;
            }
        }

        private string FindPreviewFileForExtension(string extension)
        {
            if (!String.IsNullOrWhiteSpace(previewFilePath)
                && System.IO.File.Exists(previewFilePath)
                && String.Equals(System.IO.Path.GetExtension(previewFilePath), extension,
                    StringComparison.OrdinalIgnoreCase))
            {
                return previewFilePath;
            }

            try
            {
                return System.IO.Directory.EnumerateFiles(previewFolderPath, "*" + extension)
                    .FirstOrDefault();
            }
            catch
            {
                return null;
            }
        }

        private static string GetGeneralPreviewFile()
        {
            string windowsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string hostsFile = System.IO.Path.Combine(windowsFolder, "System32", "drivers", "etc", "hosts");
            return System.IO.File.Exists(hostsFile) ? hostsFile : null;
        }

        private void FilePreviewKind_Click(object sender, RoutedEventArgs e)
        {
            previewFileByExtension = ReferenceEquals(sender, ExtensionFileContextRadio);
            useSecondaryMenuType = previewFileByExtension;
            OnPropertyChanged(nameof(IsExtensionFilePreview));
            OnPropertyChanged(nameof(PreviewHeading));
            RefreshPreviewMenu();
        }

        private void PreviewExtension_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                ApplyPreviewExtension();
                e.Handled = true;
            }
        }

        private void PreviewExtension_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            ApplyPreviewExtension();
        }

        private void ApplyPreviewExtension()
        {
            if (!TryNormalizePreviewExtension(PreviewExtension, out string extension))
            {
                StatusText = "Escribe una extensión válida, por ejemplo .txt.";
                return;
            }

            PreviewExtension = extension;
            previewFileByExtension = true;
            useSecondaryMenuType = true;
            ExtensionFileContextRadio.IsChecked = true;
            OnPropertyChanged(nameof(IsExtensionFilePreview));
            OnPropertyChanged(nameof(PreviewHeading));
            RefreshPreviewMenu();
        }

        private static bool TryNormalizePreviewExtension(string value, out string extension)
        {
            extension = (value ?? String.Empty).Trim();
            if (extension.StartsWith("*.", StringComparison.Ordinal))
            {
                extension = extension.Substring(1);
            }
            else if (!extension.StartsWith(".", StringComparison.Ordinal))
            {
                extension = "." + extension;
            }

            string suffix = extension.Length > 1 ? extension.Substring(1) : String.Empty;
            return suffix.Length > 0 && suffix.Length <= 32
                && !suffix.Contains("..") && !suffix.EndsWith(".", StringComparison.Ordinal)
                && suffix.All(character => Char.IsLetterOrDigit(character)
                    || character == '.' || character == '_' || character == '-');
        }

        private void ChoosePreviewFile_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dialog = new OpenFileDialog
            {
                Title = "Selecciona un archivo de muestra para la vista por extensión",
                InitialDirectory = System.IO.Directory.Exists(previewFolderPath) ? previewFolderPath : null,
                Filter = "Todos los archivos (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false
            };

            if (dialog.ShowDialog(this) != true || String.IsNullOrWhiteSpace(dialog.FileName))
            {
                return;
            }

            string extension = System.IO.Path.GetExtension(dialog.FileName);
            if (!TryNormalizePreviewExtension(extension, out extension))
            {
                StatusText = "El archivo de muestra debe tener una extensión.";
                return;
            }

            previewFilePath = dialog.FileName;
            PreviewExtension = extension;
            previewFileByExtension = true;
            useSecondaryMenuType = true;
            ExtensionFileContextRadio.IsChecked = true;
            OnPropertyChanged(nameof(PreviewFilePath));
            OnPropertyChanged(nameof(IsExtensionFilePreview));
            OnPropertyChanged(nameof(PreviewHeading));
            RefreshPreviewMenu();
        }

        private void ChoosePreviewFolder_Click(object sender, RoutedEventArgs e)
        {
            OpenFolderDialog dialog = new OpenFolderDialog
            {
                Title = "Selecciona la carpeta que se usará para la vista previa",
                InitialDirectory = previewFolderPath,
                Multiselect = false
            };

            if (dialog.ShowDialog(this) != true || String.IsNullOrWhiteSpace(dialog.FolderName))
            {
                return;
            }

            previewFolderPath = dialog.FolderName;
            if (isDesktopContext)
            {
                desktopPreviewPath = previewFolderPath;
            }
            else
            {
                folderPreviewPath = previewFolderPath;
            }
            OnPropertyChanged(nameof(PreviewFolderPath));
            OnPropertyChanged(nameof(PreviewFolderName));
            RefreshPreviewMenu();
            StatusText = isDesktopContext
                ? "Vista previa del Escritorio usando " + previewFolderPath + "."
                : "Vista previa del fondo de " + previewFolderPath + ".";
        }

        public string PreviewFolderPath
        {
            get { return previewFolderPath; }
        }

        public string PreviewFolderName
        {
            get
            {
                string folderPath = previewFolderPath;
                string trimmedPath = folderPath.TrimEnd(
                    System.IO.Path.DirectorySeparatorChar,
                    System.IO.Path.AltDirectorySeparatorChar);
                string folderName = System.IO.Path.GetFileName(trimmedPath);
                return String.IsNullOrWhiteSpace(folderName) ? folderPath : folderName;
            }
        }

        private void RestorePreviewSelection(MenuEntry previousSelection)
        {
            if (SelectedEntry == null && previousSelection != null && previewMenuEntries.Contains(previousSelection))
            {
                SelectedEntry = previousSelection;
            }
        }

        private void PreviewMenuControl_EntryActivated(object sender, EventArgs e)
        {
            OpenSelectedPreviewEntry();
        }

        private void OpenSelectedPreviewEntry()
        {
            if (SelectedEntry?.Kind == MenuEntryKind.Menu)
            {
                OpenSubmenu();
            }
        }

        private void PreviewMenuControl_MoveRequested(object sender, MenuEntryMoveRequestedEventArgs e)
        {
            if (!CanDropEntry(e.Source, e.Target))
            {
                return;
            }

            ObservableCollection<MenuEntry> sourceCollection = GetEditableEntries(e.Source);
            ObservableCollection<MenuEntry> targetCollection = GetEditableEntries(e.Target);
            if (!ReferenceEquals(sourceCollection, targetCollection))
            {
                return;
            }

            IList<MenuEntry> visibleEntries = sourceCollection.Where(IsPreviewEntryVisible).ToList();
            int sourceIndex = visibleEntries.IndexOf(e.Source);
            int targetIndex = visibleEntries.IndexOf(e.Target);
            if (sourceIndex >= 0 && targetIndex >= 0 && sourceIndex != targetIndex)
            {
                int destinationIndex = e.IsBelow ? targetIndex + 1 : targetIndex;
                if (sourceIndex < destinationIndex)
                {
                    destinationIndex--;
                }
                if (ReorderEntry(sourceCollection, e.Source, destinationIndex, visibleEntries))
                {
                    SelectedEntry = e.Source;
                }
            }
        }

        private bool CanDropEntry(MenuEntry source, MenuEntry target)
        {
            return source != null && target != null && !ReferenceEquals(source, target)
                && !source.IsReadOnly && !source.IsSeparator
                && !target.IsReadOnly && !target.IsSeparator;
        }

        private void AddEntryButton_Click(object sender, RoutedEventArgs e)
        {
            AddEntryButton.ContextMenu.PlacementTarget = AddEntryButton;
            AddEntryButton.ContextMenu.IsOpen = true;
        }

        private void AddCommand_Click(object sender, RoutedEventArgs e)
        {
            AddNewEntry(new MenuEntry { Name = "Nueva entrada", Executable = String.Empty });
        }

        private void AddMenu_Click(object sender, RoutedEventArgs e)
        {
            AddNewEntry(new MenuEntry { Name = "Nuevo menú", Kind = MenuEntryKind.Menu });
        }

        private void AddNewEntry(MenuEntry entry)
        {
            if (currentMode == MenuEditorMode.Extended)
            {
                entry.IsExtended = navigationPath.Count > 0 && navigationPath[navigationPath.Count - 1].IsExtended;
                if (navigationPath.Count == 0)
                {
                    entry.NewEntryScope = GetDefaultScope(extendedBaseMode);
                }
            }

            EntryPlacementSnapshot before = CaptureEntryPlacementSnapshot(entry, entry.IsExtended);
            SelectedEntry = entry;
            GetEditableEntries(entry).Add(entry);
            RefreshModeEntries();
            EntryPlacementSnapshot after = CaptureEntryPlacementSnapshot(entry, entry.IsExtended);
            undoRedoService.Record(
                () =>
                {
                    RestoreEntryPlacementSnapshot(entry, before);
                    if (ReferenceEquals(SelectedEntry, entry))
                    {
                        SelectedEntry = null;
                    }
                },
                () =>
                {
                    RestoreEntryPlacementSnapshot(entry, after);
                    SelectedEntry = entry;
                });
            StatusText = "Elemento añadido a la simulación. Completa sus datos y guarda para aplicar el cambio.";
        }

        private void BrowseExecutable_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dialog = new OpenFileDialog
            {
                Filter = "Programas (*.exe)|*.exe|Todos los archivos (*.*)|*.*",
                CheckFileExists = true
            };

            if (dialog.ShowDialog(this) == true && SelectedEntry != null)
            {
                MenuEntry entry = SelectedEntry;
                string previousExecutable = entry.Executable;
                string previousIcon = entry.Icon;
                string executablePath = dialog.FileName;

                isSelectingExecutable = true;
                try
                {
                    entry.Executable = executablePath;
                    entry.Icon = executablePath;
                }
                finally
                {
                    isSelectingExecutable = false;
                }

                if (!String.Equals(previousExecutable, entry.Executable, StringComparison.Ordinal)
                    || !String.Equals(previousIcon, entry.Icon, StringComparison.Ordinal))
                {
                    undoRedoService.BreakMerge();
                    undoRedoService.Record(
                        () =>
                        {
                            entry.Executable = previousExecutable;
                            entry.Icon = previousIcon;
                        },
                        () =>
                        {
                            entry.Executable = executablePath;
                            entry.Icon = executablePath;
                        });
                }
            }
        }

        private void PreviewCommand_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedEntry == null)
            {
                return;
            }

            CommandPreviewDialog dialog = new CommandPreviewDialog(SelectedEntry) { Owner = this };
            dialog.ShowDialog();
        }

        private void BrowseIcon_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dialog = new OpenFileDialog
            {
                Filter = "Iconos (*.ico;*.dll;*.exe)|*.ico;*.dll;*.exe|Todos los archivos (*.*)|*.*",
                CheckFileExists = true
            };

            if (dialog.ShowDialog(this) == true && SelectedEntry != null)
            {
                SelectedEntry.Icon = dialog.FileName;
                ShellDisplayResolver.LoadIconAsync(SelectedEntry);
            }
        }

        private void ClearIcon_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedEntry == null)
            {
                return;
            }

            if (!String.IsNullOrWhiteSpace(SelectedEntry.Icon))
            {
                SelectedEntry.Icon = String.Empty;
                return;
            }

            MenuEntry entry = SelectedEntry;
            bool wasExplicitlyCleared = entry.IsIconExplicitlyCleared;
            ImageSource previousIcon = entry.DisplayIcon;
            entry.IsIconExplicitlyCleared = true;
            entry.DisplayIcon = null;
            if (!wasExplicitlyCleared || previousIcon != null)
            {
                undoRedoService.Record(
                    () =>
                    {
                        entry.IsIconExplicitlyCleared = wasExplicitlyCleared;
                        entry.DisplayIcon = previousIcon;
                    },
                    () =>
                    {
                        entry.IsIconExplicitlyCleared = true;
                        entry.DisplayIcon = null;
                    });
            }

            RefreshPreviewLocally();
        }

        private void IconPath_LostFocus(object sender, RoutedEventArgs e)
        {
            if (SelectedEntry != null)
            {
                ShellDisplayResolver.LoadIconAsync(SelectedEntry);
            }
        }

        private void ExecutablePath_LostFocus(object sender, RoutedEventArgs e)
        {
            if (SelectedEntry != null)
            {
                ShellDisplayResolver.LoadIconAsync(SelectedEntry);
            }
        }

        private static string GetDefaultScope(MenuEditorMode mode)
        {
            switch (mode)
            {
                case MenuEditorMode.File:
                    return @"*\shell";
                case MenuEditorMode.Background:
                    return @"Directory\Background\shell";
                default:
                    return @"Directory\shell";
            }
        }

        private void Edit_Click(object sender, RoutedEventArgs e)
        {
            EditSelected();
        }

        private void EntriesList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (SelectedEntry == null || SelectedEntry.IsReadOnly)
            {
                return;
            }

            if (SelectedEntry.Kind == MenuEntryKind.Menu)
            {
                OpenSubmenu();
            }
            else
            {
                EditSelected();
            }
        }

        private void EntriesList_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || SelectedEntry == null)
            {
                return;
            }

            if (SelectedEntry.Kind == MenuEntryKind.Menu)
            {
                OpenSubmenu();
            }
            else
            {
                EditSelected();
            }

            e.Handled = true;
        }

        private void EditSelected()
        {
            if (SelectedEntry == null || SelectedEntry.IsReadOnly)
            {
                return;
            }

            ObservableCollection<MenuEntry> target = GetEditableEntries(SelectedEntry);
            int index = target.IndexOf(SelectedEntry);
            EntryDialog dialog = new EntryDialog(SelectedEntry, true) { Owner = this };
            if (dialog.ShowDialog() == true && index >= 0)
            {
                MenuEntry previousEntry = SelectedEntry;
                EntryPlacementSnapshot before = CaptureEntryPlacementSnapshot(previousEntry, previousEntry.IsExtended);
                target[index] = dialog.Entry;
                SynchronizeSharedEntry(previousEntry, dialog.Entry);
                SelectedEntry = dialog.Entry;
                RefreshModeEntries();
                EntryPlacementSnapshot after = CaptureEntryPlacementSnapshot(dialog.Entry, dialog.Entry.IsExtended);
                undoRedoService.Record(
                    () =>
                    {
                        RestoreReplacementPlacement(previousEntry, dialog.Entry, before);
                        SelectedEntry = previousEntry;
                    },
                    () =>
                    {
                        RestoreReplacementPlacement(dialog.Entry, previousEntry, after);
                        SelectedEntry = dialog.Entry;
                    });
                StatusText = "Elemento actualizado. Guarda para aplicar el cambio.";
            }
        }

        private void OpenSubmenu()
        {
            if (SelectedEntry == null || SelectedEntry.Kind != MenuEntryKind.Menu)
            {
                return;
            }

            navigationPath.Add(SelectedEntry);
            CurrentEntries = SelectedEntry.Children;
            SelectedEntry = null;
            OnPropertyChanged(nameof(IsFilePreviewTarget));
            OnPropertyChanged(nameof(IsFolderPreviewTarget));
            OnPropertyChanged(nameof(Breadcrumb));
        }

        private void Remove_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedEntry == null)
            {
                return;
            }

            MenuEntry removed = SelectedEntry;
            EntryPlacementSnapshot before = CaptureEntryPlacementSnapshot(removed, removed.IsExtended);
            MenuEntry parent = navigationPath.Count > 0 ? navigationPath[navigationPath.Count - 1] : null;
            List<OriginalChildrenSnapshot> originalChildrenBefore = parent == null ? null : CaptureOriginalChildren(parent);
            if (parent != null)
            {
                RemoveOriginalChild(parent, removed);
            }
            GetEditableEntries(removed).Remove(removed);
            SynchronizeSharedEntry(removed, null);
            EntryPlacementSnapshot after = CaptureEntryPlacementSnapshot(removed, removed.IsExtended);
            List<OriginalChildrenSnapshot> originalChildrenAfter = parent == null ? null : CaptureOriginalChildren(parent);
            SelectedEntry = null;
            RefreshModeEntries();
            if (parent != null)
            {
                undoRedoService.Record(
                    () =>
                    {
                        RestoreOriginalChildren(originalChildrenBefore);
                        RestoreEntryPlacementSnapshot(removed, before);
                        SelectedEntry = removed;
                    },
                    () =>
                    {
                        RestoreOriginalChildren(originalChildrenAfter);
                        RestoreEntryPlacementSnapshot(removed, after);
                        SelectedEntry = null;
                    });
            }
            else
            {
                undoRedoService.Record(
                    () =>
                    {
                        RestoreEntryPlacementSnapshot(removed, before);
                        SelectedEntry = removed;
                    },
                    () =>
                    {
                        RestoreEntryPlacementSnapshot(removed, after);
                        SelectedEntry = null;
                    });
            }
            StatusText = "Elemento quitado de la simulación. Guarda para aplicar el cambio.";
        }

        private void MoveUp_Click(object sender, RoutedEventArgs e)
        {
            MoveSelected(-1);
        }

        private void MoveDown_Click(object sender, RoutedEventArgs e)
        {
            MoveSelected(1);
        }

        private void MoveSelected(int offset)
        {
            if (!CanEditSelection)
            {
                return;
            }

            ObservableCollection<MenuEntry> target = GetEditableEntries(SelectedEntry);
            IList<MenuEntry> visibleEntries = target.Where(IsPreviewEntryVisible).ToList();
            int currentIndex = visibleEntries.IndexOf(SelectedEntry);
            int newIndex = currentIndex + offset;
            if (currentIndex < 0 || newIndex < 0 || newIndex >= visibleEntries.Count)
            {
                return;
            }

            if (!CanDropEntry(SelectedEntry, visibleEntries[newIndex]))
            {
                return;
            }

            ReorderEntry(target, SelectedEntry, newIndex, visibleEntries);
        }

        private bool ReorderEntry(ObservableCollection<MenuEntry> collection, MenuEntry entry,
            int destinationIndex, IList<MenuEntry> visibleEntries)
        {
            List<MenuEntry> before = CaptureCollectionOrder(collection);
            MoveVisibleEntry(collection, entry, destinationIndex, visibleEntries);
            List<MenuEntry> after = CaptureCollectionOrder(collection);
            if (before.SequenceEqual(after))
            {
                return false;
            }

            undoRedoService.Record(
                () => RestoreCollectionOrder(collection, before),
                () => RestoreCollectionOrder(collection, after));
            RefreshModeEntries();
            RefreshPreviewOrderLocally(collection);
            StatusText = "Orden actualizado en la simulación. Explorer puede conservar su propio orden para entradas estáticas.";
            return true;
        }

        private static void RemoveOriginalChild(MenuEntry parent, MenuEntry child)
        {
            foreach (MenuEntryRegistryLocation childLocation in child.RegistryMetadata?.Locations
                ?? Enumerable.Empty<MenuEntryRegistryLocation>())
            {
                foreach (MenuEntryRegistryLocation parentLocation in parent.RegistryMetadata?.Locations
                    ?? Enumerable.Empty<MenuEntryRegistryLocation>())
                {
                    parentLocation.OriginalChildren?.RemoveAll(keyName =>
                        String.Equals(keyName, childLocation.KeyName, StringComparison.OrdinalIgnoreCase));
                }
            }
        }

        private void SynchronizeSharedEntry(MenuEntry previous, MenuEntry replacement)
        {
            string identity = previous?.RegistryMetadata?.Locations
                .FirstOrDefault(location => location.ScopePath.StartsWith("AllFileSystemObjects\\", StringComparison.OrdinalIgnoreCase))?.Identity;
            if (identity == null)
            {
                return;
            }

            foreach (ObservableCollection<MenuEntry> entries in entriesByMode.Values)
            {
                SynchronizeSharedEntry(entries, identity, replacement);
            }
        }

        private static void SynchronizeSharedEntry(ObservableCollection<MenuEntry> entries, string identity, MenuEntry replacement)
        {
            for (int index = entries.Count - 1; index >= 0; index--)
            {
                MenuEntry entry = entries[index];
                bool matches = entry.RegistryMetadata?.Locations.Any(location =>
                    String.Equals(location.Identity, identity, StringComparison.OrdinalIgnoreCase)) == true;
                if (matches)
                {
                    if (replacement == null)
                    {
                        entries.RemoveAt(index);
                    }
                    else if (!ReferenceEquals(entry, replacement))
                    {
                        entries[index] = replacement;
                    }
                }
                else
                {
                    SynchronizeSharedEntry(entry.Children, identity, replacement);
                }
            }
        }

        private void ResetChanges_Click(object sender, RoutedEventArgs e)
        {
            if (!undoRedoService.CanUndo)
            {
                return;
            }

            MessageBoxResult result = MessageBox.Show(this,
                "Se descartarán todos los cambios sin guardar y se volverán a cargar los menús guardados. "
                + "El Registro no se modificará. ¿Quieres continuar?",
                "Restablecer cambios", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (result != MessageBoxResult.Yes)
            {
                return;
            }

            Dictionary<MenuEditorMode, ObservableCollection<MenuEntry>> reloadedEntries =
                new Dictionary<MenuEditorMode, ObservableCollection<MenuEntry>>();
            try
            {
                foreach (MenuEditorMode mode in Enum.GetValues(typeof(MenuEditorMode)))
                {
                    reloadedEntries[mode] = new ObservableCollection<MenuEntry>(MenuRegistryStore.Load(mode));
                }
            }
            catch (Exception error)
            {
                MessageBox.Show(this, "No se pudieron volver a cargar los menús.\n\n" + error.Message,
                    "Error al restablecer", MessageBoxButton.OK, MessageBoxImage.Error);
                StatusText = "No se pudieron restablecer los cambios.";
                return;
            }

            foreach (KeyValuePair<MenuEditorMode, ObservableCollection<MenuEntry>> pair in reloadedEntries)
            {
                entriesByMode[pair.Key] = pair.Value;
            }

            undoRedoService.Clear();
            SelectedEntry = null;
            SetMode(MenuEditorMode.Extended);
            StatusText = "Cambios restablecidos desde el Registro. No se modificó el Registro.";
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            SaveChanges();
        }

        private bool SaveChanges()
        {
            if (!MenuEntryValidator.TryValidate(entriesByMode.Values, out string validationError))
            {
                MessageBox.Show(this, validationError, "Revisa los menús", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            try
            {
                MenuRegistryStore.SaveAll(entriesByMode, saveGlobally);
                if (saveGlobally)
                {
                    try
                    {
                        ReloadEntriesFromRegistry();
                    }
                    catch (Exception error)
                    {
                        undoRedoService.Clear();
                        StatusText = "Cambios guardados en el Registro global, pero no se pudo actualizar la vista: " + error.Message;
                        return true;
                    }
                }

                RefreshPreviewLocally();
                undoRedoService.Clear();
                StatusText = saveGlobally
                    ? "Cambios guardados en el Registro global. Los overrides del usuario se conservan y pueden seguir prevaleciendo."
                    : "Cambios guardados en el Registro de este usuario. Explorer puede mantener su propio orden para entradas estáticas.";
                return true;
            }
            catch (Exception error)
            {
                MessageBox.Show(this, "No se pudieron guardar los cambios en el registro.\n\n" + error.Message,
                    "Error al guardar", MessageBoxButton.OK, MessageBoxImage.Error);
                StatusText = "No se pudieron guardar todos los cambios.";
                return false;
            }
        }

        private void ReloadEntriesFromRegistry()
        {
            Dictionary<MenuEditorMode, ObservableCollection<MenuEntry>> reloadedEntries =
                new Dictionary<MenuEditorMode, ObservableCollection<MenuEntry>>();
            foreach (MenuEditorMode mode in Enum.GetValues(typeof(MenuEditorMode)))
            {
                reloadedEntries[mode] = new ObservableCollection<MenuEntry>(MenuRegistryStore.Load(mode));
            }

            foreach (KeyValuePair<MenuEditorMode, ObservableCollection<MenuEntry>> pair in reloadedEntries)
            {
                entriesByMode[pair.Key] = pair.Value;
            }

            navigationPath.Clear();
            SelectedEntry = null;
            CurrentEntries = CreateModeEntries(currentMode);
            OnPropertyChanged(nameof(Breadcrumb));
        }

        private void OpenRegistry_Click(object sender, RoutedEventArgs e)
        {
            Program.OpenRegedit();
        }

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            SettingsDialog dialog = new SettingsDialog(ShowPreviewIcons) { Owner = this };
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            try
            {
                AppSettingsStore.SaveShowPreviewIcons(dialog.ShowPreviewIcons);
                ShowPreviewIcons = dialog.ShowPreviewIcons;
            }
            catch (Exception error)
            {
                MessageBox.Show(this, "No se pudo guardar la configuración.\n\n" + error.Message,
                    "Error de configuración", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void About_Click(object sender, RoutedEventArgs e)
        {
            string version = typeof(MainWindow).Assembly.GetName().Version?.ToString() ?? "";
            MessageBox.Show(this, "ShellEd\nEditor de menús contextuales de Windows\nVersión " + version,
                "Acerca de ShellEd", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private static string ContextName(MenuEditorMode mode)
        {
            switch (mode)
            {
                case MenuEditorMode.File:
                    return "archivo";
                case MenuEditorMode.Folder:
                    return "carpeta";
                case MenuEditorMode.Background:
                    return "fondo de carpeta";
                default:
                    return "menú extendido";
            }
        }

        private string CurrentContextName(MenuEditorMode mode)
        {
            if (isDesktopContext && mode == MenuEditorMode.Background)
            {
                return "Escritorio";
            }

            return ContextName(mode);
        }

        private void CurrentEntries_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            OnPropertyChanged(nameof(EmptyMessage));
            RefreshPreviewLocally();
        }

        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}

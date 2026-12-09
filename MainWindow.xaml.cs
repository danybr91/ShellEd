using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace ShellEd
{
    public partial class MainWindow : Window, INotifyPropertyChanged
    {
        private sealed class EntryPlacement
        {
            public ObservableCollection<MenuEntry> Collection { get; set; }
            public MenuEntry Entry { get; set; }
            public int Index { get; set; }
        }

        private sealed class EntryPlacementSnapshot
        {
            public bool IsExtended { get; set; }
            public List<EntryPlacement> Placements { get; set; } = new List<EntryPlacement>();
        }

        private sealed class OriginalChildrenSnapshot
        {
            public MenuEntryRegistryLocation Location { get; set; }
            public List<string> Children { get; set; }
        }

        private readonly Dictionary<MenuEditorMode, ObservableCollection<MenuEntry>> entriesByMode =
            new Dictionary<MenuEditorMode, ObservableCollection<MenuEntry>>();
        private readonly List<MenuEntry> navigationPath = new List<MenuEntry>();
        private readonly ObservableCollection<MenuEntry> previewMenuEntries = new ObservableCollection<MenuEntry>();
        private readonly UndoRedoService undoRedoService = new UndoRedoService();
        private readonly Dictionary<string, object> selectedEntryValues = new Dictionary<string, object>();
        private MenuEditorMode currentMode;
        private MenuEditorMode extendedBaseMode = MenuEditorMode.Folder;
        private int previewRequestId;
        private string previewFolderPath = GetInitialPreviewFolder();
        private string previewFilePath;
        private string previewExtension = ".txt";
        private bool previewFileByExtension;
        private bool showPreviewIcons;
        private Point dragStartPoint;
        private MenuEntry dragCandidate;
        private MenuEntry dropIndicatorEntry;
        private ObservableCollection<MenuEntry> currentEntries;
        private MenuEntry selectedEntry;
        private string statusText;

        public MainWindow()
        {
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
            if (String.IsNullOrWhiteSpace(StatusText))
            {
                StatusText = "Selecciona una entrada para editarla; arrástrala para cambiar su orden.";
            }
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
                RefreshPreviewMenu();
            }
        }

        public ObservableCollection<MenuEntry> PreviewMenuEntries
        {
            get { return previewMenuEntries; }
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
                OnPropertyChanged(nameof(HasSelection));
                OnPropertyChanged(nameof(CanEditSelection));
                OnPropertyChanged(nameof(CanChangeEntryKind));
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

        public bool CanChangeEntryKind
        {
            get
            {
                return CanEditSelection && (SelectedEntry.Kind != MenuEntryKind.Menu
                    || (SelectedEntry.Children.Count == 0
                        && SelectedEntry.RegistryMetadata?.Locations.Any(location => location.OriginalChildren?.Count > 0) != true));
            }
        }

        public bool CanToggleExtendedEntry
        {
            get
            {
                return CanEditSelection
                    && SelectedEntry.RegistryMetadata?.Locations.Any(location => location.HasLocalMachine) != true;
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
            object currentValue = GetEntryPropertyValue(entry, e.PropertyName);
            selectedEntryValues[e.PropertyName] = currentValue;

            if (e.PropertyName == nameof(MenuEntry.IsExtended))
            {
                if (entry.RegistryMetadata?.Locations.Any(location => location.HasLocalMachine) == true)
                {
                    entry.IsExtended = entry.RegistryMetadata.Locations.First(location => location.HasLocalMachine).IsExtended;
                    return;
                }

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
                    RefreshPreviewMenu();
                }
                EntryPlacementSnapshot after = CaptureEntryPlacementSnapshot(entry, entry.IsExtended);
                undoRedoService.Record(
                    () => RestoreEntryPlacementSnapshot(entry, before),
                    () => RestoreEntryPlacementSnapshot(entry, after));
                StatusText = entry.IsExtended
                    ? "La entrada ahora se muestra solo en el menú extendido."
                    : "La entrada vuelve a mostrarse en el menú normal.";
                return;
            }

            if (!undoRedoService.IsApplying && !Equals(previousValue, currentValue))
            {
                string mergeKey = entry.GetHashCode() + ":" + e.PropertyName;
                undoRedoService.Record(
                    () => SetEntryPropertyValue(entry, e.PropertyName, previousValue),
                    () => SetEntryPropertyValue(entry, e.PropertyName, currentValue),
                    mergeKey);
            }

            SynchronizeSharedEntry(entry, entry);
            if (e.PropertyName == nameof(MenuEntry.Kind) || e.PropertyName == nameof(MenuEntry.Icon)
                || e.PropertyName == nameof(MenuEntry.Executable))
            {
                ShellDisplayResolver.LoadIconAsync(entry);
            }
            StatusText = "Cambios en la simulación. Guarda para aplicar el cambio.";
        }

        private void UndoRedoService_StateChanged(object sender, EventArgs e)
        {
            OnPropertyChanged(nameof(CanUndo));
            OnPropertyChanged(nameof(CanRedo));
        }

        private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
            {
                return;
            }

            if (e.Key == Key.Z)
            {
                undoRedoService.BreakMerge();
                if (undoRedoService.Undo())
                {
                    StatusText = "Se deshizo el último cambio.";
                }
                e.Handled = true;
            }
            else if (e.Key == Key.Y)
            {
                undoRedoService.BreakMerge();
                if (undoRedoService.Redo())
                {
                    StatusText = "Se rehizo el último cambio.";
                }
                e.Handled = true;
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
            RefreshPreviewMenu();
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

                return SelectedEntry.IsReadOnly
                    ? "Entrada proporcionada por Windows o una extensión. Solo lectura."
                    : "Entrada estática editable desde la vista previa.";
            }
        }

        public bool CanGoBack
        {
            get { return navigationPath.Count > 0; }
        }

        public bool IsExtendedMode
        {
            get { return currentMode == MenuEditorMode.Extended; }
        }

        public bool IsFilePreviewTarget
        {
            get { return navigationPath.Count == 0 && extendedBaseMode == MenuEditorMode.File; }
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
                        + ContextName(extendedBaseMode).ToLowerInvariant() + ".";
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
                    ? "Menú de " + ContextName(extendedBaseMode).ToLowerInvariant() + " · Mayús"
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
                SetContextTarget(mode);
            }
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            RefreshPreviewMenu();
        }

        private void MainWindow_Closed(object sender, EventArgs e)
        {
            ++previewRequestId;
        }

        private void SetContextTarget(MenuEditorMode target)
        {
            extendedBaseMode = target;
            FileContextRadio.IsChecked = target == MenuEditorMode.File;
            FolderContextRadio.IsChecked = target == MenuEditorMode.Folder;
            BackgroundContextRadio.IsChecked = target == MenuEditorMode.Background;
            SetMode(MenuEditorMode.Extended);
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
            OnPropertyChanged(nameof(Breadcrumb));
            OnPropertyChanged(nameof(CanGoBack));
            StatusText = "Mostrando las entradas normales y extendidas de "
                + ContextName(extendedBaseMode).ToLowerInvariant() + ".";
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
                return;
            }

            MenuEditorMode target = currentMode == MenuEditorMode.Extended ? extendedBaseMode : currentMode;
            if (navigationPath.Count == 0)
            {
                int requestId = ++previewRequestId;
                bool includeExtended = currentMode == MenuEditorMode.Extended;
                try
                {
                    IntPtr owner = new WindowInteropHelper(this).EnsureHandle();
                    IList<MenuEntry> shellEntries;
                    if (target == MenuEditorMode.Background)
                    {
                        shellEntries = await ShellContextMenuReader.ReadFolderBackgroundAsync(
                            previewFolderPath, owner, includeExtended);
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

                    if (requestId == previewRequestId && IsLoaded)
                    {
                        foreach (MenuEntry entry in MergeShellEntries(shellEntries, CurrentEntries))
                        {
                            previewMenuEntries.Add(entry);
                        }
                        RestorePreviewSelection(previousSelection);
                    }
                }
                catch (Exception error)
                {
                    if (requestId == previewRequestId && IsLoaded)
                    {
                        StatusText = "No se pudo leer el menú de Windows: " + error.Message;
                    }
                }
                return;
            }

            ++previewRequestId;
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

        private bool IsPreviewEntryVisible(MenuEntry entry)
        {
            return entry != null && !(navigationPath.Count > 0
                && currentMode != MenuEditorMode.Extended && entry.IsExtended);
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
            RefreshPreviewMenu();
        }

        private static IList<MenuEntry> MergeShellEntries(IList<MenuEntry> shellEntries,
            ObservableCollection<MenuEntry> editableEntries)
        {
            List<List<MenuEntry>> shellGroups = new List<List<MenuEntry>>();
            List<MenuEntry> shellGroup = new List<MenuEntry>();
            bool keptPowerRenameShellEntry = false;

            foreach (MenuEntry shellEntry in shellEntries)
            {
                if (IsPowerRenameShellEntry(shellEntry))
                {
                    if (keptPowerRenameShellEntry)
                    {
                        continue;
                    }

                    keptPowerRenameShellEntry = true;
                }

                if (shellEntry.IsSeparator)
                {
                    if (shellGroup.Count > 0)
                    {
                        shellGroups.Add(shellGroup);
                        shellGroup = new List<MenuEntry>();
                    }
                    continue;
                }

                shellGroup.Add(shellEntry);
            }

            if (shellGroup.Count > 0)
            {
                shellGroups.Add(shellGroup);
            }

            Dictionary<MenuEntry, MenuEntry> matchedEntries = new Dictionary<MenuEntry, MenuEntry>();
            HashSet<MenuEntry> matchedEditableEntries = new HashSet<MenuEntry>();
            for (int groupIndex = 0; groupIndex < shellGroups.Count; groupIndex++)
            {
                foreach (MenuEntry shellEntry in shellGroups[groupIndex])
                {
                    string shellName = NormalizeMenuName(shellEntry.Name);
                    MenuEntry match = editableEntries.FirstOrDefault(entry =>
                        !entry.IsSeparator && !matchedEditableEntries.Contains(entry)
                        && ResolvedNamesMatch(shellName, entry.RegistryMetadata))
                        ?? editableEntries.FirstOrDefault(entry =>
                            !entry.IsSeparator && !matchedEditableEntries.Contains(entry)
                            && NamesMatch(shellName, entry.Name, entry.RegistryMetadata));
                    if (match != null)
                    {
                        match.DisplayIcon = shellEntry.DisplayIcon ?? match.DisplayIcon;
                        match.IsEnabled = shellEntry.IsEnabled;
                        match.ShortcutText = shellEntry.ShortcutText;
                        matchedEntries.Add(shellEntry, match);
                        matchedEditableEntries.Add(match);
                    }
                }
            }

            int insertionGroup = shellGroups.FindIndex(group => group.Any(shellEntry =>
                !shellEntry.IsSeparator && matchedEntries.ContainsKey(shellEntry)));
            if (insertionGroup < 0 && editableEntries.Any(entry => !entry.IsSeparator))
            {
                shellGroups.Add(new List<MenuEntry>());
                insertionGroup = shellGroups.Count - 1;
            }

            List<List<MenuEntry>> mergedGroups = new List<List<MenuEntry>>();
            for (int groupIndex = 0; groupIndex < shellGroups.Count; groupIndex++)
            {
                List<MenuEntry> group = shellGroups[groupIndex];
                List<MenuEntry> mergedGroup = new List<MenuEntry>();

                foreach (MenuEntry shellEntry in group)
                {
                    if (matchedEntries.ContainsKey(shellEntry))
                    {
                        mergedGroup.Add(matchedEntries[shellEntry]);
                        continue;
                    }

                    mergedGroup.Add(shellEntry);
                }

                if (groupIndex == insertionGroup)
                {
                    mergedGroup.AddRange(editableEntries.Where(entry =>
                        !entry.IsSeparator && !matchedEditableEntries.Contains(entry)));
                }

                if (mergedGroup.Count > 0)
                {
                    mergedGroups.Add(mergedGroup);
                }
            }

            List<MenuEntry> result = new List<MenuEntry>();
            foreach (List<MenuEntry> group in mergedGroups)
            {
                if (result.Count > 0)
                {
                    result.Add(new MenuEntry { IsSeparator = true, IsReadOnly = true });
                }
                result.AddRange(group);
            }

            return ShellContextMenuReader.NormalizeSeparators(result);
        }

        private static bool IsPowerRenameShellEntry(MenuEntry entry)
        {
            if (entry == null || !entry.IsReadOnly || String.IsNullOrWhiteSpace(entry.Name))
            {
                return false;
            }

            string normalizedName = String.Join(" ", NormalizeMenuName(entry.Name)
                .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            return normalizedName.Equals("Cambiar nombre con PowerRename", StringComparison.OrdinalIgnoreCase)
                || normalizedName.Equals("Cambiar el nombre con PowerRename", StringComparison.OrdinalIgnoreCase)
                || normalizedName.Equals("Rename with PowerRename", StringComparison.OrdinalIgnoreCase);
        }

        private static bool ResolvedNamesMatch(string shellName, MenuEntryRegistryMetadata metadata)
        {
            return metadata?.Locations.Any(location =>
                String.Equals(shellName, NormalizeMenuName(location.ResolvedOriginalName), StringComparison.OrdinalIgnoreCase)) == true;
        }

        private static bool NamesMatch(string shellName, string entryName, MenuEntryRegistryMetadata metadata)
        {
            string normalizedShellName = NormalizeMenuName(shellName);
            if (normalizedShellName.Equals(NormalizeMenuName(entryName), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return metadata?.Locations.Any(location =>
                normalizedShellName.Equals(NormalizeMenuName(location.ResolvedOriginalName), StringComparison.OrdinalIgnoreCase)) == true;
        }

        private static string NormalizeMenuName(string name)
        {
            return (name ?? String.Empty).Replace("&", String.Empty).Trim();
        }

        private static string GetInitialPreviewFolder()
        {
            string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            return System.IO.Directory.Exists(documents)
                ? documents
                : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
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
            OnPropertyChanged(nameof(PreviewFolderPath));
            RefreshPreviewMenu();
            StatusText = "Vista previa del fondo de " + previewFolderPath + ".";
        }

        public string PreviewFolderPath
        {
            get { return previewFolderPath; }
        }

        private void RestorePreviewSelection(MenuEntry previousSelection)
        {
            if (SelectedEntry == null && previousSelection != null && previewMenuEntries.Contains(previousSelection))
            {
                SelectedEntry = previousSelection;
            }
        }

        private void PreviewMenuList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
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

        private void PreviewMenuList_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || SelectedEntry == null)
            {
                return;
            }

            OpenSelectedPreviewEntry();
            e.Handled = true;
        }

        private void PreviewMenuList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            ClearDropIndicator();
            dragStartPoint = e.GetPosition(PreviewMenuList);
            ListBoxItem item = ItemsControl.ContainerFromElement(PreviewMenuList, e.OriginalSource as DependencyObject) as ListBoxItem;
            dragCandidate = item?.DataContext as MenuEntry;
            if (dragCandidate == null || !CanEditEntry(dragCandidate))
            {
                dragCandidate = null;
            }
        }

        private void PreviewMenuList_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || dragCandidate == null)
            {
                return;
            }

            Point position = e.GetPosition(PreviewMenuList);
            if (Math.Abs(position.X - dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(position.Y - dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            DragDrop.DoDragDrop(PreviewMenuList, dragCandidate, DragDropEffects.Move);
            dragCandidate = null;
        }

        private void PreviewMenuList_DragOver(object sender, DragEventArgs e)
        {
            MenuEntry source = e.Data.GetData(typeof(MenuEntry)) as MenuEntry;
            ListBoxItem item = ItemsControl.ContainerFromElement(PreviewMenuList, e.OriginalSource as DependencyObject) as ListBoxItem;
            MenuEntry target = item?.DataContext as MenuEntry;
            if (CanDropEntry(source, target))
            {
                bool below = e.GetPosition(item).Y >= item.ActualHeight / 2;
                SetDropIndicator(target, below);
                e.Effects = DragDropEffects.Move;
            }
            else
            {
                ClearDropIndicator();
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void PreviewMenuList_Drop(object sender, DragEventArgs e)
        {
            MenuEntry source = e.Data.GetData(typeof(MenuEntry)) as MenuEntry;
            ListBoxItem item = ItemsControl.ContainerFromElement(PreviewMenuList, e.OriginalSource as DependencyObject) as ListBoxItem;
            MenuEntry target = item?.DataContext as MenuEntry;
            if (!CanDropEntry(source, target))
            {
                ClearDropIndicator();
                return;
            }

            ObservableCollection<MenuEntry> sourceCollection = GetEditableEntries(source);
            ObservableCollection<MenuEntry> targetCollection = GetEditableEntries(target);
            if (!ReferenceEquals(sourceCollection, targetCollection))
            {
                ClearDropIndicator();
                return;
            }

            IList<MenuEntry> visibleEntries = sourceCollection.Where(IsPreviewEntryVisible).ToList();
            int sourceIndex = visibleEntries.IndexOf(source);
            int targetIndex = visibleEntries.IndexOf(target);
            if (sourceIndex >= 0 && targetIndex >= 0 && sourceIndex != targetIndex)
            {
                List<MenuEntry> before = CaptureCollectionOrder(sourceCollection);
                bool below = e.GetPosition(item).Y >= item.ActualHeight / 2;
                int destinationIndex = below ? targetIndex + 1 : targetIndex;
                if (sourceIndex < destinationIndex)
                {
                    destinationIndex--;
                }
                MoveVisibleEntry(sourceCollection, source, destinationIndex, visibleEntries);
                List<MenuEntry> after = CaptureCollectionOrder(sourceCollection);
                if (!before.SequenceEqual(after))
                {
                    undoRedoService.Record(
                        () => RestoreCollectionOrder(sourceCollection, before),
                        () => RestoreCollectionOrder(sourceCollection, after));
                }
                SelectedEntry = source;
            }
            ClearDropIndicator();
            e.Handled = true;
        }

        private void SetDropIndicator(MenuEntry entry, bool below)
        {
            if (!ReferenceEquals(dropIndicatorEntry, entry) && dropIndicatorEntry != null)
            {
                dropIndicatorEntry.IsDropTarget = false;
            }

            dropIndicatorEntry = entry;
            if (dropIndicatorEntry != null)
            {
                dropIndicatorEntry.DropIndicatorIsBelow = below;
                dropIndicatorEntry.IsDropTarget = true;
            }
        }

        private void ClearDropIndicator()
        {
            if (dropIndicatorEntry != null)
            {
                dropIndicatorEntry.IsDropTarget = false;
                dropIndicatorEntry.DropIndicatorIsBelow = false;
                dropIndicatorEntry = null;
            }
        }

        private bool CanDropEntry(MenuEntry source, MenuEntry target)
        {
            return source != null && target != null && !ReferenceEquals(source, target)
                && CanEditEntry(source) && CanEditEntry(target);
        }

        private static bool CanEditEntry(MenuEntry entry)
        {
            return entry != null && !entry.IsReadOnly && !entry.IsSeparator;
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
                SelectedEntry.Executable = dialog.FileName;
                ShellDisplayResolver.LoadIconAsync(SelectedEntry);
            }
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
            OnPropertyChanged(nameof(Breadcrumb));
            OnPropertyChanged(nameof(CanGoBack));
        }

        private void GoBack_Click(object sender, RoutedEventArgs e)
        {
            if (!CanGoBack)
            {
                return;
            }

            navigationPath.RemoveAt(navigationPath.Count - 1);
            CurrentEntries = navigationPath.Count == 0
                ? CreateModeEntries(currentMode)
                : navigationPath[navigationPath.Count - 1].Children;
            SelectedEntry = null;
            OnPropertyChanged(nameof(IsFilePreviewTarget));
            OnPropertyChanged(nameof(Breadcrumb));
            OnPropertyChanged(nameof(CanGoBack));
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
            if (SelectedEntry == null)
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

            List<MenuEntry> before = CaptureCollectionOrder(target);
            MoveVisibleEntry(target, SelectedEntry, newIndex, visibleEntries);
            List<MenuEntry> after = CaptureCollectionOrder(target);
            undoRedoService.Record(
                () => RestoreCollectionOrder(target, before),
                () => RestoreCollectionOrder(target, after));
            RefreshModeEntries();
            StatusText = "Orden actualizado en la simulación. Explorer puede conservar su propio orden para entradas estáticas.";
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

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            string validationError = ValidateEntries(entriesByMode.Values.SelectMany(entries => entries));
            if (validationError != null)
            {
                MessageBox.Show(this, validationError, "Revisa los menús", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                MenuRegistryStore.SaveAll(entriesByMode);

                RefreshPreviewMenu();
                undoRedoService.Clear();
                StatusText = "Cambios guardados en el registro del usuario. Explorer puede mantener su propio orden para entradas estáticas.";
            }
            catch (Exception error)
            {
                undoRedoService.Clear();
                MessageBox.Show(this, "No se pudieron guardar los cambios en el registro.\n\n" + error.Message,
                    "Error al guardar", MessageBoxButton.OK, MessageBoxImage.Error);
                StatusText = "No se pudieron guardar todos los cambios.";
            }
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

        private string ValidateEntries(IEnumerable<MenuEntry> entries)
        {
            foreach (MenuEntry entry in entries)
            {
                if (String.IsNullOrWhiteSpace(entry.Name))
                {
                    return "Cada elemento necesita un nombre visible.";
                }

                if (entry.Kind == MenuEntryKind.Menu && entry.Children.Count == 0)
                {
                    return "Añade al menos una entrada dentro de cada menú.";
                }

                if (entry.Kind == MenuEntryKind.Command && entry.Children.Count > 0)
                {
                    return "Elimina los subelementos antes de cambiar un menú a entrada de comando.";
                }

                if (entry.Kind == MenuEntryKind.Command && String.IsNullOrWhiteSpace(entry.Executable)
                    && entry.RegistryMetadata == null)
                {
                    return "Selecciona el programa de cada entrada de comando.";
                }

                string childError = ValidateEntries(entry.Children);
                if (childError != null)
                {
                    return childError;
                }
            }

            return null;
        }

        private void CurrentEntries_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            OnPropertyChanged(nameof(EmptyMessage));
            RefreshPreviewMenu();
        }

        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}

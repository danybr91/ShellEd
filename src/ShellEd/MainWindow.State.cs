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
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ShellEd
{
    public partial class MainWindow
    {
        private readonly Dictionary<MenuEditorMode, ObservableCollection<MenuEntry>> entriesByMode =
            new Dictionary<MenuEditorMode, ObservableCollection<MenuEntry>>();
        private readonly List<MenuEntry> navigationPath = new List<MenuEntry>();
        private readonly ObservableCollection<MenuEntry> previewMenuEntries = new ObservableCollection<MenuEntry>();
        private readonly ExtensionMenuEntry.Session extensions;
        private readonly ExternalCommandMenuEntry.Session externalCommands = new();
        private readonly CancellationTokenSource modernCatalogCancellation = new();
        private Task<(IList<ModernMenuEntry> Entries, int Unreadable)> modernCatalogTask;
        private readonly DispatcherTimer packageChangeTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };
        private PackageChangeWatcher packageWatcher;
        private bool isModernMenu;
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
        private bool showExtendedEntries;
        private bool showPreviewIcons;
        private bool isPreviewLoading;
        private bool isSelectingExecutable;
        private ObservableCollection<MenuEntry> currentEntries;
        private MenuEntry selectedEntry;
        private bool isDiscardingChanges;
        private bool isResolvingChanges;
        private bool isUpdatingEntry;
        private bool isRemovingEntry;
        private bool isSynchronizing;
        private bool isRefreshingPreview;
        private bool isLoadingExtensions;
        private readonly Dictionary<string, Task> modernTitleReads = new Dictionary<string, Task>(StringComparer.OrdinalIgnoreCase);
        private string specificScope;
        private string statusText;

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

        public ICollectionView PreviewMenuEntries
        {
            get
            {
                ICollectionView view = CollectionViewSource.GetDefaultView(previewMenuEntries);
                if (view.Filter == null) view.Filter = IsPreviewItemVisible;
                return view;
            }
        }

        private bool IsPreviewItemVisible(object item)
        {
            if (item is not MenuEntry entry || (!showExtendedEntries && entry.IsExtended)) return false;
            if (!entry.IsSeparator) return true;

            // De varios separadores seguidos se conserva el primero, siempre que haya entradas visibles a ambos lados.
            int index = previewMenuEntries.IndexOf(entry);
            int previous = index - 1;
            while (previous >= 0 && !showExtendedEntries && previewMenuEntries[previous].IsExtended) previous--;
            return previous >= 0 && !previewMenuEntries[previous].IsSeparator
                && previewMenuEntries.Skip(index + 1).Any(next => !next.IsSeparator && (showExtendedEntries || !next.IsExtended));
        }

        public bool SupportsModernMenu { get; } = WindowsMenuSupport.SupportsModernMenu();
        public bool IsModernMenu => isModernMenu;
        public bool IsClassicMenu => !isModernMenu;
        public int MenuPresentationIndex
        {
            get => isModernMenu ? 1 : 0;
            set
            {
                if (value >= 0 && value <= 1) SetMenuPresentation(value == 1);
            }
        }

        /// <summary>Menú elegido en Windows y el que muestra el Explorador, que no cambia hasta que se reinicia.</summary>
        private bool windowsUsesModern;
        private bool explorerShowsModern;
        private int explorerProcessId;

        private bool IsExplorerRestartPending => windowsUsesModern != explorerShowsModern;

        public bool ShowsWindowsMenu => !CanChangeWindowsMenu;
        public bool CanChangeWindowsMenu => isModernMenu != windowsUsesModern || IsExplorerRestartPending;
        public string ChangeWindowsMenuText => isModernMenu != windowsUsesModern
            ? "Usar este menú en Windows"
            : "Reiniciar el Explorador";

        private void UpdateWindowsMenu()
        {
            windowsUsesModern = WindowsMenuSupport.UsesModernMenu();
            int processId = ExplorerProcess.GetShellProcessId();
            if (processId != 0 && processId != explorerProcessId)
            {
                // Un Explorador recién iniciado ya aplica el menú elegido.
                explorerProcessId = processId;
                explorerShowsModern = windowsUsesModern;
            }
            NotifyWindowsMenuChanged();
        }

        private void NotifyWindowsMenuChanged()
        {
            OnPropertyChanged(nameof(ShowsWindowsMenu));
            OnPropertyChanged(nameof(CanChangeWindowsMenu));
            OnPropertyChanged(nameof(ChangeWindowsMenuText));
        }

        private async void ChangeWindowsMenu()
        {
            const string title = "Menú de Windows";
            const string closesFolders = "Al reiniciar el Explorador se cerrarán las ventanas de carpetas abiertas.";
            UpdateWindowsMenu();
            if (!CanChangeWindowsMenu) return;

            bool modern = isModernMenu;
            string menu = modern ? "moderno" : "clásico";
            if (modern == windowsUsesModern)
            {
                if (MessageDialog.Show(this, closesFolders + "\n\n¿Quieres reiniciarlo ahora?", title,
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            }
            else
            {
                try
                {
                    IList<string> unexpected = modern ? WindowsMenuSupport.FindUnexpectedOverrides() : new List<string>();
                    if (unexpected.Count > 0 && MessageDialog.Show(this,
                        "Para activar el menú moderno hay que borrar estas claves del Registro, que contienen algo más que el ajuste del menú clásico:\n\n"
                        + string.Join("\n", unexpected) + "\n\n¿Quieres borrarlas con todo su contenido?", title,
                        MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;

                    if (MessageDialog.Show(this,
                        $"Windows pasará a usar el menú {menu} para tu usuario. Para aplicarlo hay que reiniciar el Explorador. {closesFolders}\n\n"
                        + "¿Quieres cambiar el menú y reiniciarlo ahora?",
                        title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

                    WindowsMenuSupport.SetUsesModernMenu(modern);
                    UpdateWindowsMenu();
                }
                catch (Exception error)
                {
                    UpdateWindowsMenu();
                    MessageDialog.Show(this, "No se pudo cambiar el menú de Windows.\n\n" + error.Message, title,
                        MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
            }

            await RestartExplorerAsync($"Explorador reiniciado. Windows usa ahora el menú {menu}.");
        }

        private void SetMenuPresentation(bool modern)
        {
            if (isModernMenu == modern || (modern && !SupportsModernMenu)) return;
            if (!ResolvePendingChanges(modern ? "pasar al menú moderno" : "pasar al menú clásico"))
            {
                OnPropertyChanged(nameof(IsModernMenu));
                OnPropertyChanged(nameof(IsClassicMenu));
                OnPropertyChanged(nameof(MenuPresentationIndex));
                return;
            }

            isModernMenu = modern;
            OnPropertyChanged(nameof(IsModernMenu));
            OnPropertyChanged(nameof(CopyText));
            OnPropertyChanged(nameof(IsClassicMenu));
            OnPropertyChanged(nameof(MenuPresentationIndex));
            NotifyWindowsMenuChanged();
            SetMode(currentMode);
        }

        private string GetModernPreviewExtension()
        {
            if (extendedBaseMode != MenuEditorMode.File) return null;
            return previewFileByExtension ? SpecificExtension : Path.GetExtension(GetGeneralPreviewFile() ?? string.Empty);
        }

        private async Task<(IList<ModernMenuEntry> Entries, int Unreadable)> GetModernCatalogAsync()
        {
            var task = modernCatalogTask ??= ModernMenuCatalog.LoadAsync(modernCatalogCancellation.Token);
            try
            {
                return await task;
            }
            catch
            {
                if (ReferenceEquals(task, modernCatalogTask)) modernCatalogTask = null;
                throw;
            }
        }

        /// <summary>Olvida la lista de aplicaciones para que la próxima consulta vuelva a leerla.</summary>
        private void ForgetModernCatalog()
        {
            modernCatalogTask = null;
            modernTitleReads.Clear();
        }

        private void WatchPackages()
        {
            if (!SupportsModernMenu) return;
            packageChangeTimer.Tick += (sender, e) =>
            {
                packageChangeTimer.Stop();
                ReloadModernCatalog();
            };
            packageWatcher = new PackageChangeWatcher();
            packageWatcher.Changed += () => Dispatcher.BeginInvoke(new Action(() =>
            {
                // Al instalar una aplicación llegan varios avisos seguidos.
                packageChangeTimer.Stop();
                packageChangeTimer.Start();
            }));
        }

        /// <summary>Vuelve a leer las aplicaciones y actualiza la vista previa solo si han cambiado sus extensiones.</summary>
        private async void ReloadModernCatalog()
        {
            var previous = modernCatalogTask;
            modernCatalogTask = null;
            try
            {
                var current = await GetModernCatalogAsync();
                if (previous?.IsCompletedSuccessfully == true
                    && ModernMenuCatalog.HasSameEntries(previous.Result.Entries, current.Entries)) return;
            }
            catch (Exception)
            {
                // La vista previa volverá a intentarlo y mostrará el error.
            }

            modernTitleReads.Clear();
            if (IsLoaded) RefreshPreviewMenu();
        }

        /// <summary>Obtiene el catálogo moderno después de leer los títulos que Windows muestra en sus menús.</summary>
        private async Task<(IList<ModernMenuEntry> Entries, int Unreadable)> GetTitledModernCatalogAsync()
        {
            var catalog = GetModernCatalogAsync();
            string extension = GetModernPreviewExtension() ?? string.Empty;
            // Los menús generales se leen una sola vez; los de cada extensión, cuando se consultan.
            await ReadModernTitlesAsync(string.Empty);
            if (extension.Length > 0) await ReadModernTitlesAsync(extension);
            return await catalog;
        }

        private Task ReadModernTitlesAsync(string extension)
        {
            if (!modernTitleReads.TryGetValue(extension, out Task read))
            {
                modernTitleReads[extension] = read = ReadModernTitlesCoreAsync(extension);
            }
            return read;
        }

        private async Task ReadModernTitlesCoreAsync(string extension)
        {
            IntPtr owner = new WindowInteropHelper(this).EnsureHandle();
            async Task ReadTitles(Func<Task<IList<MenuEntry>>> read)
            {
                try
                {
                    extensions.RememberTitles(await read());
                }
                catch (Exception)
                {
                    // Sin el título real se muestra el identificador de la extensión.
                }
            }

            if (extension.Length > 0)
            {
                await ReadTitles(() => WindowsMenuEntry.ReadFileByExtensionAsync(extension, FindPreviewFileForExtension(extension), owner, true));
                return;
            }

            await ReadTitles(() => WindowsMenuEntry.ReadFolderAsync(previewFolderPath, owner, true));
            await ReadTitles(() => WindowsMenuEntry.ReadFolderBackgroundAsync(previewFolderPath, owner, true, false));
            string file = GetGeneralPreviewFile();
            if (file != null) await ReadTitles(() => WindowsMenuEntry.ReadFileAsync(file, owner, true));
        }

        private async Task RefreshModernPreviewAsync(int requestId, MenuEditorMode target, bool desktop)
        {
            string extension = GetModernPreviewExtension();
            bool IsCurrent() => requestId == previewRequestId && IsLoaded && IsModernMenu;
            try
            {
                var result = await GetTitledModernCatalogAsync();
                if (IsCurrent())
                {
                    modernPreviewExtensions = extensions.GetModernPreview(result.Entries.Where(entry => entry.Matches(target, desktop, extension)));
                    FillModernPreview();
                    if (result.Unreadable > 0) StatusText = $"No se pudieron leer {result.Unreadable} manifiestos.";
                    if (unreadableModernEntries > 0) StatusText = $"No se pudieron leer {unreadableModernEntries} entradas propias. Sus archivos se conservan.";
                }
            }
            catch (Exception error)
            {
                if (IsCurrent())
                {
                    modernPreviewExtensions = new List<ModernMenuEntry>();
                    FillModernPreview();
                    StatusText = "No se pudieron leer las extensiones de otras aplicaciones: " + error.Message;
                }
            }
            finally
            {
                if (requestId == previewRequestId) IsPreviewLoading = false;
            }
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
                // La lista anula la selección mientras se vuelve a llenar.
                if (isRefreshingPreview && value == null) return;
                if (ReferenceEquals(selectedEntry, value) || isDiscardingChanges || isResolvingChanges) return;
                if (isUpdatingEntry && (!isRemovingEntry || value != null)) return;
                if (selectedEntry != null)
                {
                    selectedEntry.PropertyChanged -= SelectedEntry_PropertyChanged;
                }

                selectedEntry = value;
                if (selectedEntry != null)
                {
                    selectedEntry.PropertyChanged += SelectedEntry_PropertyChanged;
                    TrackSelectedEntryValues(selectedEntry);
                }
                RunPreviewRefresh(() => OnPropertyChanged(nameof(SelectedEntry)));
                UpdateCommandValidationMessage();
                UpdateEntryVisibilityButtons();
                OnPropertyChanged(nameof(HasSelection));
                OnPropertyChanged(nameof(CanEditSelection));
                OnPropertyChanged(nameof(CanToggleExtendedEntry));
                OnPropertyChanged(nameof(SelectionDescription));
                NotifyScope();
                NotifyPlacement();
            }
        }

        private const string ContextChangeAction = "cambiar de menú";

        public string SelectedEntryScope
        {
            get
            {
                MenuEntry root = navigationPath.Count > 0 ? navigationPath[0] : SelectedEntry;
                string text = root is OwnModernMenuEntry modern ? ModernMenuScope.Describe(modern.Scope)
                    : root != null && GetScope(root) is { } scope ? MenuScopeDescription.Describe(scope) : null;
                return text == null ? String.Empty : "Se aplica a: " + text + (navigationPath.Count > 0 ? " (como su menú)" : null);
            }
        }

        /// <summary>Submenú cuyo contenido se está editando, o null en el primer nivel.</summary>
        public MenuEntry OpenMenu => navigationPath.LastOrDefault();

        /// <summary>Entradas propias o editables del primer nivel, aunque haya un submenú abierto.</summary>
        private IList<MenuEntry> RootEntries => navigationPath.Count == 0 ? CurrentEntries : CreateModeEntries(currentMode);

        /// <summary>Lo que muestra la vista previa, sin el contenido de los submenús de las entradas.</summary>
        private IEnumerable<MenuEntry> ShownEntries => previewMenuEntries.Concat(previewMenuEntries.OfType<ModernSampleEntry>().SelectMany(entry => entry.Children));

        public bool IsInSubmenu        {
            get { return navigationPath.Count > 0; }
        }

        private void RunPreviewRefresh(Action refresh)
        {
            bool previous = isRefreshingPreview;
            isRefreshingPreview = true;
            try
            {
                refresh();
            }
            finally
            {
                isRefreshingPreview = previous;
            }
        }

        /// <summary>Vuelve a enlazar la selección después de llenar la vista previa.</summary>
        private void SyncPreviewSelection()
        {
            MenuEntry entry = SelectedEntry;
            if (entry == null) return;

            if (ShownEntries.Contains(entry))
            {
                RunPreviewRefresh(() => OnPropertyChanged(nameof(SelectedEntry)));
            }
            else if (CurrentEntries?.Contains(entry) != true)
            {
                SelectedEntry = entry.Origin == null ? null
                    : ShownEntries.FirstOrDefault(candidate => candidate.Origin == entry.Origin && candidate.Verb == entry.Verb);
            }
        }

        private static string GetIdentity(MenuEntry entry)
        {
            return entry?.RegistryMetadata?.Locations.FirstOrDefault()?.Identity;
        }

        private static MenuEntry FindByIdentity(IEnumerable<MenuEntry> entries, string identity)
        {
            return identity == null ? null : entries?.FirstOrDefault(candidate => candidate.RegistryMetadata?.Locations
                .Any(location => String.Equals(location.Identity, identity, StringComparison.OrdinalIgnoreCase)) == true);
        }

        public bool HasSelection
        {
            get { return SelectedEntry != null; }
        }

        public bool CanEditSelection
        {
            get { return SelectedEntry?.CanEdit == true; }
        }

        public bool CanToggleExtendedEntry
        {
            get { return CanEditSelection; }
        }

        public bool CanRequestElevation
        {
            get { return !WindowsPrivileges.IsAdministrator(); }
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
            // Al guardar se vuelven a leer los valores: no es un cambio de quien edita.
            if (isSynchronizing) return;
            entry.SaveError = null;
            UpdateCommandValidationMessage();

            if (e.PropertyName == nameof(MenuEntry.IsExtended))
            {
                UpdateEntryVisibilityButtons();
                if (IsClassicMenu) SetExtendedPreview(entry.IsExtended);
                PreviewMenuEntries.Refresh();

                if (entry is ExternalCommandMenuEntry || undoRedoService.IsApplying)
                {
                    return;
                }

                EntryPlacementSnapshot before = CaptureEntryPlacementSnapshot(entry, (bool)previousValue);
                if (navigationPath.Count == 0)
                {
                    isUpdatingEntry = true;
                    try
                    {
                        MoveEntryClassification(entry);
                    }
                    finally
                    {
                        isUpdatingEntry = false;
                    }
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
                undoRedoService.Record(Describe(entry) + (entry.IsExtended ? " movido al menú extendido" : " movido al menú normal"),
                    () => RestoreEntryPlacementSnapshot(entry, before),
                    () => RestoreEntryPlacementSnapshot(entry, after), owner: entry);
                StatusText = entry.IsExtended
                    ? "La vista previa la mostrará solo en el menú extendido. Guarda para aplicar el cambio al " + SaveTargetDescription + "."
                    : "La vista previa la mostrará en el menú normal. Guarda para aplicar el cambio al " + SaveTargetDescription + ".";
                return;
            }

            if (!undoRedoService.IsApplying && !isSelectingExecutable && !Equals(previousValue, currentValue))
            {
                string mergeKey = entry.GetHashCode() + ":" + e.PropertyName;
                undoRedoService.Record(DescribeChange(entry, e.PropertyName),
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
                    entry, mergeKey, previousValue, currentValue);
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

        /// <summary>Nombre de una entrada en el historial. Se anota al hacer el cambio, así que no cambia después.</summary>
        private static string Describe(MenuEntry entry) => (entry.IsMenu && entry.CanEdit ? "Menú " : null) + "«" + entry.Name + "»";

        private static string DescribeChange(MenuEntry entry, string property) => property switch
        {
            nameof(MenuEntry.Name) => "Nombre cambiado a «" + entry.Name + "»",
            nameof(MenuEntry.Executable) => "Ejecutable de «" + entry.Name + "» cambiado",
            nameof(MenuEntry.Parameters) => "Parámetros de «" + entry.Name + "» cambiados",
            nameof(MenuEntry.Icon) => "Icono de «" + entry.Name + "» cambiado",
            _ => "«" + entry.Name + "» cambiado"
        };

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
            if (SelectedEntry?.CanEdit != true || SelectedEntry.Kind != MenuEntryKind.Command)
            {
                CommandValidationPanel.Visibility = Visibility.Collapsed;
                return;
            }

            string error = CommandValidationService.GetWarning(SelectedEntry);
            bool isValid = error == null;
            string color = isValid ? "Ok" : "Warning";
            CommandValidationPanel.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, color + "Fill");
            CommandValidationPanel.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, color + "Line");
            CommandValidationIcon.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, color + "Badge");
            CommandValidationSymbol.Text = isValid ? "✓" : "!";
            CommandValidationText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, color + "Text");
            CommandValidationText.Text = isValid
                ? "No se detectan problemas en la ruta ni en los parámetros."
                : error;
            CommandValidationPanel.Visibility = Visibility.Visible;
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
                else if (scope.StartsWith(RegistryMenuEntry.ExtensionScopePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    AddMode(modes, MenuEditorMode.File);
                }
                else if (scope.StartsWith(@"Directory\Background\shell", StringComparison.OrdinalIgnoreCase)
                    || scope.StartsWith(RegistryMenuEntry.DesktopScope, StringComparison.OrdinalIgnoreCase))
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
            foreach (ObservableCollection<MenuEntry> entries in AllEntries)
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
                    placements.Add(new EntryPlacement { Collection = entries, Entry = entry, Index = index, Previous = entries.Take(index).ToList() });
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

        private void RestoreEntryPlacements(MenuEntry entry, IList<EntryPlacement> placements)
        {
            string identity = GetSynchronizedEntryIdentity(entry);
            HashSet<ObservableCollection<MenuEntry>> visited = new HashSet<ObservableCollection<MenuEntry>>();
            foreach (ObservableCollection<MenuEntry> entries in AllEntries)
            {
                RemoveSynchronizedEntry(entries, entry, identity, visited);
            }

            foreach (EntryPlacement placement in placements.OrderBy(item => item.Index))
            {
                if (!placement.Collection.Contains(placement.Entry))
                {
                    placement.Collection.Insert(placement.FindIndex(), placement.Entry);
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

        public string SelectionDescription
        {
            get
            {
                if (SelectedEntry == null)
                {
                    return "Selecciona o crea una entrada para editarla";
                }

                if (SelectedEntry is ModernMenuEntry)
                {
                    return SelectedEntry.Name + "\n\n" + SelectedEntry.Origin
                        + "\n\nEsta entrada es de otra aplicación: solo puedes elegir dónde sale, u ocultarla desde «Extensiones».";
                }

                if (!SelectedEntry.CanEdit && !SelectedEntry.IsSeparator)
                {
                    string origin = SelectedEntry.Origin ?? SelectedEntry.RegistryMetadata?.Locations.FirstOrDefault()?.Identity
                        ?? SelectedEntry.Verb ?? "Windows o una extensión del Explorador";
                    string description = SelectedEntry.VisibilitySetting != null
                        ? "La visibilidad y la posición se aplican a todo el ámbito de esta entrada para el usuario actual."
                        : SelectedEntry.IsDefault ? "Acción predeterminada protegida." : "Esta entrada no se puede editar. Si procede de una extensión, puedes ocultarla o mostrarla desde «Extensiones».";
                    if (SelectedEntry.VisibilitySetting is { CanChangeExtended: false, IsWindowsVerb: false })
                    {
                        description += "\nMayús está definido para todo el equipo. Para cambiarlo, ejecuta ShellEd como administrador.";
                    }
                    return SelectedEntry.Name + "\n\n" + origin + "\n\n" + description;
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
            get { return CurrentEntries == null || CurrentEntries.Count == 0 ? "No hay entradas estáticas en este nivel. Usa «Nuevo elemento»." : String.Empty; }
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

            if (!ResolvePendingChanges(ContextChangeAction))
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
            SwitchSpecificScope();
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
            SelectHistory();
            CurrentEntries = CreateModeEntries(mode);
            OnPropertyChanged(nameof(IsInSubmenu));
            OnPropertyChanged(nameof(OpenMenu));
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
            if (IsModernMenu) return new ObservableCollection<MenuEntry>(GetVisibleModernEntries());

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

            if (IsModernMenu) return modernEntries;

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

        private static bool IsInExtendedTarget(MenuEntry entry, MenuEditorMode target) => IsInScope(GetScope(entry), target);

        private static bool IsInScope(string scope, MenuEditorMode target)
        {
            if (scope == null)
            {
                return target == MenuEditorMode.Folder;
            }

            switch (target)
            {
                case MenuEditorMode.File:
                    return scope.Equals(@"*\shell", StringComparison.OrdinalIgnoreCase)
                        || scope.Equals(@"AllFileSystemObjects\shell", StringComparison.OrdinalIgnoreCase)
                        || scope.StartsWith(RegistryMenuEntry.ExtensionScopePrefix, StringComparison.OrdinalIgnoreCase);
                case MenuEditorMode.Background:
                    return scope.Equals(@"Directory\Background\shell", StringComparison.OrdinalIgnoreCase)
                        || scope.Equals(RegistryMenuEntry.DesktopScope, StringComparison.OrdinalIgnoreCase);
                default:
                    return scope.Equals(@"Directory\shell", StringComparison.OrdinalIgnoreCase)
                        || scope.Equals(@"Folder\shell", StringComparison.OrdinalIgnoreCase)
                        || scope.Equals(@"AllFileSystemObjects\shell", StringComparison.OrdinalIgnoreCase);
            }
        }

        private async void RefreshPreviewMenu()
        {
            RunPreviewRefresh(previewMenuEntries.Clear);
            if (CurrentEntries == null || !IsLoaded)
            {
                ++previewRequestId;
                IsPreviewLoading = false;
                return;
            }

            MenuEditorMode target = currentMode == MenuEditorMode.Extended ? extendedBaseMode : currentMode;
            int requestId = ++previewRequestId;
            IsPreviewLoading = true;
            if (IsModernMenu)
            {
                await RefreshModernPreviewAsync(requestId, target, isDesktopContext);
                return;
            }

            const bool includeExtended = true;
            try
            {
                IntPtr owner = new WindowInteropHelper(this).EnsureHandle();
                string? association = null;
                async Task<IList<MenuEntry>> ReadShellEntries(bool includeExtended)
                {
                    IList<MenuEntry> shellEntries;
                    if (target == MenuEditorMode.Background)
                    {
                        shellEntries = await WindowsMenuEntry.ReadFolderBackgroundAsync(
                            previewFolderPath, owner, includeExtended, isDesktopContext);
                    }
                    else if (target == MenuEditorMode.Folder)
                    {
                        shellEntries = await WindowsMenuEntry.ReadFolderAsync(
                            previewFolderPath, owner, includeExtended);
                    }
                    else if (previewFileByExtension)
                    {
                        if (!TryNormalizePreviewExtension(PreviewExtension, out string extension))
                        {
                            throw new InvalidOperationException("Escribe una extensión válida, por ejemplo .txt.");
                        }

                        association = extension;
                        string sampleFilePath = FindPreviewFileForExtension(extension);
                        shellEntries = await WindowsMenuEntry.ReadFileByExtensionAsync(
                            extension, sampleFilePath, owner, includeExtended);
                    }
                    else
                    {
                        string filePath = GetGeneralPreviewFile();
                        if (String.IsNullOrWhiteSpace(filePath) || !System.IO.File.Exists(filePath))
                        {
                            throw new InvalidOperationException("No se encontró el archivo genérico para consultar el menú.");
                        }

                        association = System.IO.Path.GetExtension(filePath);
                        shellEntries = await WindowsMenuEntry.ReadFileAsync(
                            filePath, owner, includeExtended);
                    }

                    return shellEntries;
                }

                IList<MenuEntry> normalEntries = await ReadShellEntries(false);
                if (requestId != previewRequestId) return;
                IList<MenuEntry> shellEntries = await ReadShellEntries(includeExtended);
                WindowsMenuEntry.MarkExtendedEntries(shellEntries, normalEntries);
                // La primera consulta de un proceso puede llegar sin las extensiones modernas, que parecerían exclusivas de Mayús.
                if (requestId == previewRequestId && shellEntries.Any(entry => entry.IsExtended && Guid.TryParse(entry.Verb, out _)))
                {
                    WindowsMenuEntry.MarkExtendedEntries(shellEntries, await ReadShellEntries(false));
                }

                if (requestId == previewRequestId && IsLoaded)
                {
                    // Windows todavía devuelve lo que se ha quitado sin guardar: se reconoce para no mostrarlo.
                    var removed = removedEntries.Where(item => item.Value == null && item.Key.RegistryMetadata != null).Select(item => item.Key).ToList();
                    var preview = MenuPreviewComposer.Compose(shellEntries, RootEntries.Where(IsPreviewEntryVisible).Concat(removed).ToList());
                    externalCommands.Attach(preview, target, isDesktopContext, association, saveGlobally, includeExtended);
                    extensions.RememberTitles(preview);
                    // Windows no da identificador a algunas entradas válidas, como la de Microsoft Defender: solo sobran las que tampoco tienen nombre.
                    for (int index = preview.Count - 1; index >= 0; index--)
                    {
                        if (preview[index] is WindowsMenuEntry entry && !entry.IsSeparator
                            && (ModernMenuSlots.IsOwnClass(entry.Verb) || (entry.Origin == null && string.IsNullOrWhiteSpace(entry.Verb) && string.IsNullOrWhiteSpace(entry.Name)) || extensions.IsHiddenEntry(entry, target, isDesktopContext, association)))
                        {
                            preview.RemoveAt(index);
                        }
                    }
                    windowsPreview = WindowsMenuEntry.NormalizeSeparators(preview).ToList();
                    FillPreview(windowsPreview.Where(entry => !removed.Contains(entry)));
                    RunPreviewRefresh(NormalizePreviewSeparators);
                }
            }
            catch (Exception error)
            {
                if (requestId == previewRequestId && IsLoaded)
                {
                    StatusText = "No se pudo leer el menú de Windows: " + error.Message;
                }
            }
            finally
            {
                if (requestId == previewRequestId)
                {
                    IsPreviewLoading = false;
                }
            }
        }

        private void FillPreview(IEnumerable<MenuEntry> entries)
        {
            RunPreviewRefresh(() =>
            {
                previewMenuEntries.Clear();
                foreach (MenuEntry entry in entries)
                {
                    previewMenuEntries.Add(entry);
                }
                // Al añadir un separador aún faltan las entradas siguientes, y el filtro lo da por el último.
                PreviewMenuEntries.Refresh();
            });
            UpdatePendingChanges();
            SyncPreviewSelection();
        }

        private void RefreshPreviewLocally()
        {
            if (CurrentEntries == null || !IsLoaded)
            {
                return;
            }

            if (IsModernMenu)
            {
                // Si todavía se está leyendo, al terminar se mostrará con los cambios.
                if (!IsPreviewLoading) FillModernPreview();
                return;
            }

            List<MenuEntry> editableEntries = GetPreviewEditableEntries();
            RunPreviewRefresh(() =>
            {
                UpdateRootPreview(editableEntries);
                PreviewMenuEntries.Refresh();
            });
            SyncPreviewSelection();
        }

        private void UpdateRootPreview(List<MenuEntry> editableEntries)
        {
            HashSet<MenuEntry> currentEntries = new HashSet<MenuEntry>(editableEntries);
            for (int index = previewMenuEntries.Count - 1; index >= 0; index--)
            {
                MenuEntry entry = previewMenuEntries[index];
                if (entry.CanEdit
                    && (!currentEntries.Contains(entry) || !IsPreviewEntryVisible(entry)))
                {
                    // Al recargar el Registro las entradas se vuelven a crear.
                    if (FindByIdentity(editableEntries, GetIdentity(entry)) is { } reloaded && !previewMenuEntries.Contains(reloaded)) previewMenuEntries[index] = reloaded;
                    else previewMenuEntries.RemoveAt(index);
                }
            }

            foreach (MenuEntry entry in editableEntries)
            {
                if (previewMenuEntries.Contains(entry)) continue;
                if (windowsPreview.Contains(entry)) RestorePreviewEntry(entry);
                else if (RegistryMenuEntry.HasPreviewChanges(entry)) previewMenuEntries.Insert(FindEditablePreviewInsertionIndex(entry, editableEntries), entry);
            }

            NormalizePreviewSeparators();
        }

        /// <summary>El menú completo que devolvió Windows la última vez, también con lo que se ha quitado después.</summary>
        private List<MenuEntry> windowsPreview = new List<MenuEntry>();

        /// <summary>Devuelve una entrada al sitio que tenía en el menú de Windows, con sus separadores.</summary>
        private void RestorePreviewEntry(MenuEntry entry)
        {
            int source = windowsPreview.IndexOf(entry);
            int index = 0;
            for (int previous = source - 1; previous >= 0 && index == 0; previous--) index = previewMenuEntries.IndexOf(windowsPreview[previous]) + 1;
            foreach (MenuEntry item in windowsPreview.Skip(Math.Max(0, source - 1)).Take(source == 0 ? 2 : 3))
            {
                if ((ReferenceEquals(item, entry) || item.IsSeparator) && !previewMenuEntries.Contains(item)) previewMenuEntries.Insert(index++, item);
            }
        }

        private List<MenuEntry> GetPreviewEditableEntries()
        {
            return CreateModeEntries(currentMode).Where(IsPreviewEntryVisible).ToList();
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
            // El contenido de los submenús se actualiza solo.
            if (CurrentEntries == null || !IsLoaded || IsInSubmenu)
            {
                return;
            }

            if (IsModernMenu)
            {
                RefreshPreviewLocally();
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
            List<MenuEntry> desired = previewMenuEntries.ToList();
            for (int index = 0; index < editableSlots.Count; index++)
            {
                desired[editableSlots[index]] = orderedEntries[index];
            }
            RunPreviewRefresh(() =>
            {
                MenuEntryOrdering.ApplyOrder(previewMenuEntries, desired);
                NormalizePreviewSeparators();
                PreviewMenuEntries.Refresh();
            });
            SyncPreviewSelection();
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
            return entry != null;
        }

        private bool IsEntryShownForOrdering(MenuEntry entry) => IsShownWith(entry, SelectedEntry);

        private bool IsShownWith(MenuEntry entry, MenuEntry other)
        {
            return entry != null && (IsInSubmenu ? CurrentEntries : ShownEntries).Contains(entry)
                && (showExtendedEntries || !entry.IsExtended)
                // En el menú moderno solo se ordenan las del mismo grupo.
                && (!ShowsModernRoot || other == null || ModernPreviewComposer.IsInExtensions(entry) == ModernPreviewComposer.IsInExtensions(other));
        }

        private static List<MenuEntry> CaptureCollectionOrder(ObservableCollection<MenuEntry> collection)
        {
            return collection.ToList();
        }

        private void RestoreCollectionOrder(ObservableCollection<MenuEntry> collection, IList<MenuEntry> order)
        {
            MenuEntryOrdering.ApplyOrder(collection, order);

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

        private string GetSpecificScope()
        {
            if (isDesktopContext) return RegistryMenuEntry.DesktopScope;
            return extendedBaseMode == MenuEditorMode.File && previewFileByExtension
                && TryNormalizePreviewExtension(PreviewExtension, out string extension)
                    ? RegistryMenuEntry.ExtensionScopePrefix + extension + @"\shell"
                    : null;
        }

        /// <summary>Carga las entradas propias de la extensión o del Escritorio elegidos.</summary>
        private bool SwitchSpecificScope()
        {
            string scope = GetSpecificScope();
            if (String.Equals(specificScope, scope, StringComparison.OrdinalIgnoreCase)) return true;
            if (!ResolvePendingChanges(ContextChangeAction)) return false;

            try
            {
                SwitchSpecificEntries(scope);
            }
            catch (Exception error)
            {
                StatusText = "No se pudo leer el menú: " + error.Message;
            }
            return true;
        }

        /// <summary>Entradas de otras extensiones, o del Escritorio, que tienen historial.</summary>
        private readonly Dictionary<string, Dictionary<MenuEditorMode, List<MenuEntry>>> otherSpecificEntries =
            new Dictionary<string, Dictionary<MenuEditorMode, List<MenuEntry>>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Cambia las entradas de una extensión por las de otra. Las que tienen historial se conservan para poder volver.</summary>
        private void SwitchSpecificEntries(string scope)
        {
            string previous = specificScope;
            if (previous != null && histories.Any(item => !item.Key.IsModern && item.Value.Texts.Count > 0
                && string.Equals(item.Key.Scope, previous, StringComparison.OrdinalIgnoreCase)))
            {
                otherSpecificEntries[previous] = entriesByMode.ToDictionary(item => item.Key,
                    item => item.Value.Where(entry => RegistryMenuEntry.HasScope(entry, previous)).ToList());
            }
            else if (previous != null)
            {
                // Al volver se leerán otra vez y serán otras: si se recordaran estas, parecería que se han quitado.
                foreach (MenuEntry entry in knownEntries.Where(item => RegistryMenuEntry.HasScope(item.Value ?? item.Key, previous)).Select(item => item.Key).ToList())
                {
                    knownEntries.Remove(entry);
                }
            }

            specificScope = scope;
            Dictionary<MenuEditorMode, List<MenuEntry>> known = null;
            if (scope != null) otherSpecificEntries.Remove(scope, out known);
            RegistryMenuEntry.SwitchSpecificEntries(entriesByMode, previous, scope, known);
            if (navigationPath.Count == 0) CurrentEntries = CreateModeEntries(currentMode);
            SelectHistory();
            LeaveMissingEntries();
            NotifyNavigationChanged();
            UpdatePendingChanges();
        }

        private bool SelectPreviewExtension(string extension)
        {
            bool previousByExtension = previewFileByExtension;
            string previousExtension = specificScope?.StartsWith(RegistryMenuEntry.ExtensionScopePrefix,
                StringComparison.OrdinalIgnoreCase) == true ? specificScope.Split('\\')[1] : PreviewExtension;
            PreviewExtension = extension;
            previewFileByExtension = true;
            if (!SwitchSpecificScope())
            {
                previewFileByExtension = previousByExtension;
                PreviewExtension = previousExtension;
                UpdateContextSelectorState(extendedBaseMode, isDesktopContext);
                return false;
            }

            useSecondaryMenuType = true;
            ExtensionFileContextRadio.IsChecked = true;
            GeneralFileContextRadio.IsChecked = false;
            OnPropertyChanged(nameof(IsExtensionFilePreview));
            OnPropertyChanged(nameof(PreviewHeading));
            RefreshPreviewMenu();
            return true;
        }

        private void ApplyPreviewExtension(bool refreshUnchanged)
        {
            if (extendedBaseMode != MenuEditorMode.File || !previewFileByExtension) return;
            if (!TryNormalizePreviewExtension(PreviewExtension, out string extension))
            {
                StatusText = "Escribe una extensión válida, por ejemplo .txt.";
                return;
            }

            if (!refreshUnchanged && String.Equals(specificScope, GetSpecificScope(), StringComparison.OrdinalIgnoreCase))
            {
                PreviewExtension = extension;
                return;
            }

            SelectPreviewExtension(extension);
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

        private bool CanDropEntry(MenuEntry source, MenuEntry target)
        {
            return source != null && target != null && !ReferenceEquals(source, target)
                && source.CanReorder && target.CanReorder;
        }

        private string GetDefaultScope(MenuEditorMode mode)
        {
            if (specificScope != null) return specificScope;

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

        private bool ReorderEntry(ObservableCollection<MenuEntry> collection, MenuEntry entry,
            int destinationIndex, IList<MenuEntry> visibleEntries)
        {
            List<MenuEntry> before = CaptureCollectionOrder(collection);
            MenuEntryOrdering.MoveVisible(collection, entry, destinationIndex, visibleEntries);
            ShareOpenMenu();
            List<MenuEntry> after = CaptureCollectionOrder(collection);
            if (before.SequenceEqual(after))
            {
                return false;
            }

            undoRedoService.Record(Describe(entry) + " cambiado de sitio",
                () => RestoreCollectionOrder(collection, before),
                () => RestoreCollectionOrder(collection, after), owner: entry);
            RefreshModeEntries();
            RefreshPreviewOrderLocally(collection);
            StatusText = "Orden actualizado en la simulación. Explorer puede conservar su propio orden para entradas estáticas.";
            return true;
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

        private async void OfferExplorerRestart()
        {
            const string message = "El cambio se ha guardado, pero el Explorador de Windows no lo aplicará hasta que se reinicie. "
                + "Al reiniciarlo se cerrarán las ventanas de carpetas abiertas.\n\n¿Quieres reiniciarlo ahora?";
            if (MessageDialog.Show(this, message, "Extensiones", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                StatusText = "Cambios guardados. Se verán cuando se reinicie el Explorador de Windows.";
                return;
            }

            await RestartExplorerAsync("Explorador reiniciado. Si has recuperado una extensión, vuelve a abrir ShellEd para verla en la vista previa.");
        }

        private async Task RestartExplorerAsync(string completedText)
        {
            try
            {
                // La vista del Escritorio la proporciona el Explorador: no debe cerrarse mientras se lee.
                for (int attempt = 0; IsPreviewLoading && attempt < 100; attempt++) await Task.Delay(100);
                StatusText = "Reiniciando el Explorador de Windows…";
                await ExplorerProcess.RestartAsync();
                if (!IsLoaded) return;
                UpdateWindowsMenu();
                RefreshPreviewMenu();
                StatusText = completedText;
            }
            catch (Exception error)
            {
                StatusText = "No se pudo reiniciar el Explorador: " + error.Message;
            }
        }

        private void ReloadEntriesFromRegistry()
        {
            List<string> openMenus = navigationPath.Select(GetIdentity).ToList();
            string selectedIdentity = GetIdentity(SelectedEntry);
            foreach (var (mode, entries) in RegistryMenuEntry.LoadAll(specificScope)) entriesByMode[mode] = entries;
            RegistryMenuEntry.ForgetRemoved();
            otherSpecificEntries.Clear();
            foreach (MenuEntry entry in knownEntries.Keys.Where(entry => entry is not OwnModernMenuEntry).ToList()) knownEntries.Remove(entry);

            navigationPath.Clear();
            ObservableCollection<MenuEntry> level = CreateModeEntries(currentMode);
            foreach (string identity in openMenus)
            {
                MenuEntry menu = FindByIdentity(level, identity);
                if (menu?.Kind != MenuEntryKind.Menu) break;
                navigationPath.Add(menu);
                level = menu.Children;
            }

            if (SelectedEntry?.CanEdit == true) SelectedEntry = null;
            CurrentEntries = level;
            if (selectedIdentity != null) SelectedEntry = FindByIdentity(level, selectedIdentity);
            NotifyNavigationChanged();
            UpdatePendingChanges();
        }

        private void NotifyNavigationChanged()
        {
            OnPropertyChanged(nameof(IsInSubmenu));
            OnPropertyChanged(nameof(OpenMenu));
            OnPropertyChanged(nameof(IsFilePreviewTarget));
            OnPropertyChanged(nameof(IsFolderPreviewTarget));
            OnPropertyChanged(nameof(IsFolderContextPreviewTarget));
            OnPropertyChanged(nameof(Breadcrumb));
            NotifyScope();
        }

        /// <summary>Sale del submenú abierto si al deshacer o rehacer deja de existir.</summary>
        private void LeaveMissingSubmenu()
        {
            IEnumerable<MenuEntry> level = CreateModeEntries(currentMode);
            foreach (MenuEntry menu in navigationPath)
            {
                if (!level.Contains(menu))
                {
                    SetMode(currentMode);
                    return;
                }
                level = menu.Children;
            }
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

        private void OpenSelectedPreviewEntry()
        {
            if (SelectedEntry?.Kind == MenuEntryKind.Menu)
            {
                OpenSubmenu();
            }
        }

        private void AddNewEntry(MenuEntry entry)
        {
            // Los menús solo tienen un nivel de submenú.
            if (IsInSubmenu && entry.IsMenu) return;

            if (navigationPath.Count == 0)
            {
                if (extendedBaseMode == MenuEditorMode.File && previewFileByExtension && specificScope == null)
                {
                    StatusText = "Escribe una extensión válida, por ejemplo .txt.";
                    return;
                }

                if (IsModernMenu && (!EnsureModernSlot() || !EnsureModernCertificate())) return;
            }

            if (currentMode == MenuEditorMode.Extended && IsClassicMenu)
            {
                entry.IsExtended = navigationPath.Count > 0 && navigationPath[navigationPath.Count - 1].IsExtended;
                if (navigationPath.Count == 0)
                {
                    entry.NewEntryScope = GetDefaultScope(extendedBaseMode);
                }
            }

            InsertNewEntry(entry, Describe(entry) + " creado", () => GetEditableEntries(entry).Add(entry));
            StatusText = "Elemento añadido a la simulación. Completa sus datos y guarda para aplicar el cambio.";
        }

        private void DuplicateSelectedEntry()
        {
            if (SelectedEntry is OwnModernMenuEntry modern)
            {
                DuplicateModernEntry(modern);
                return;
            }
            if (SelectedEntry is not RegistryMenuEntry { CanEdit: true } source) return;

            RegistryMenuEntry copy;
            try
            {
                copy = source.Duplicate();
            }
            catch (Exception error)
            {
                StatusText = "No se pudo duplicar la entrada: " + error.Message;
                return;
            }

            copy.Name = CreateCopyName(source.Name, CurrentEntries);
            List<ObservableCollection<MenuEntry>> targets = new List<ObservableCollection<MenuEntry>> { GetEditableEntries(source) };
            if (navigationPath.Count == 0)
            {
                copy.NewEntryScope = GetScope(source);
                if (!copy.IsExtended)
                {
                    // Una entrada de archivos y carpetas está en los dos menús.
                    targets = GetEntryModes(copy, extendedBaseMode).Select(mode => entriesByMode[mode]).ToList();
                }
            }

            InsertNewEntry(copy, Describe(source) + " duplicado", () =>
            {
                foreach (ObservableCollection<MenuEntry> entries in targets)
                {
                    int index = entries.IndexOf(entries.Contains(source) ? source : FindByIdentity(entries, GetIdentity(source)));
                    entries.Insert(index < 0 ? entries.Count : index + 1, copy);
                }
            });
            ShellDisplayResolver.LoadIconAsync(copy);
            StatusText = "Entrada duplicada en la simulación. Edita la copia y guarda para aplicar el cambio.";
        }

        private static string CreateCopyName(string name, IEnumerable<MenuEntry> siblings)
        {
            HashSet<string> used = new HashSet<string>(siblings.Select(entry => entry.Name ?? String.Empty), StringComparer.CurrentCultureIgnoreCase);
            string copyName = name + " - copia";
            for (int number = 2; used.Contains(copyName); number++)
            {
                copyName = name + " - copia (" + number + ")";
            }
            return copyName;
        }

        /// <summary>Inserta y selecciona una entrada nueva, y registra el cambio para poder deshacerlo.</summary>
        /// <param name="isNew">La entrada se crea ahora. Si se mueve o se recupera, conserva su fecha.</param>
        private void InsertNewEntry(MenuEntry entry, string text, Action insert, bool isNew = true)
        {
            if (isNew)
            {
                foreach (MenuEntry item in entry.Children.Prepend(entry)) item.Created = DateTime.UtcNow;
            }
            EntryPlacementSnapshot before = CaptureEntryPlacementSnapshot(entry, entry.IsExtended);
            if (entry.IsExtended) SetExtendedPreview(true);
            insert();
            ShareOpenMenu();
            RefreshModeEntries();
            SelectedEntry = entry;
            EntryPlacementSnapshot after = CaptureEntryPlacementSnapshot(entry, entry.IsExtended);
            undoRedoService.Record(text,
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
                }, owner: entry);
        }

        /// <summary>Un menú de archivos y carpetas está en los dos sitios: los dos muestran el mismo contenido.</summary>
        private void ShareOpenMenu()
        {
            if (navigationPath.Count > 0) SynchronizeSharedEntry(navigationPath[0], navigationPath[0]);
        }

        private void OpenSubmenu()
        {
            if (SelectedEntry?.CanEdit != true || SelectedEntry.Kind != MenuEntryKind.Menu)
            {
                return;
            }

            MenuEntry menu = SelectedEntry;
            SelectedEntry = null;
            navigationPath.Add(menu);
            CurrentEntries = menu.Children;
            NotifyNavigationChanged();
            StatusText = menu.Children.Count == 0 ? "Submenú vacío. Usa «Nuevo elemento» para añadir su contenido." : String.Empty;
        }

        private void CloseSubmenu()
        {
            if (navigationPath.Count == 0) return;

            MenuEntry menu = navigationPath[navigationPath.Count - 1];
            SelectedEntry = null;
            navigationPath.RemoveAt(navigationPath.Count - 1);
            CurrentEntries = navigationPath.Count > 0
                ? navigationPath[navigationPath.Count - 1].Children
                : CreateModeEntries(currentMode);
            SelectedEntry = menu;
            NotifyNavigationChanged();
            StatusText = String.Empty;
        }

        private void MoveSelected(int offset)
        {
            if (!CanEditSelection)
            {
                return;
            }

            ObservableCollection<MenuEntry> target = GetEditableEntries(SelectedEntry);
            IList<MenuEntry> visibleEntries = target
                .Where(entry => entry.CanReorder && IsEntryShownForOrdering(entry)).ToList();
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
    }
}

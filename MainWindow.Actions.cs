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
    public partial class MainWindow
    {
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
            if ((e.Key == Key.LeftShift || e.Key == Key.RightShift) && !e.IsRepeat && IsClassicMenu
                && Keyboard.FocusedElement is not TextBoxBase && Keyboard.FocusedElement is not PasswordBox)
            {
                SetExtendedPreview(!showExtendedEntries);
            }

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

        private void EditorTextBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            undoRedoService.BreakMerge();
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
            WatchPackages();
            RefreshPreviewMenu();
            StartModernMenu();
        }

        private void MenuPresentation_Click(object sender, RoutedEventArgs e)
        {
            if (sender is RadioButton button) SetMenuPresentation((string)button.Tag == "Modern");
        }

        private void ChangeWindowsMenu_Click(object sender, RoutedEventArgs e) => ChangeWindowsMenu();

        private void RefreshPreview_Click(object sender, RoutedEventArgs e)
        {
            // El menú clásico también muestra extensiones de las aplicaciones modernas.
            ForgetModernCatalog();
            RefreshPreviewMenu();
        }

        private void SetExtendedPreview(bool show)
        {
            if (showExtendedEntries == show) return;
            showExtendedEntries = show;
            OnPropertyChanged(nameof(ShowExtendedEntries));
            if (IsClassicMenu) PreviewMenuEntries.Refresh();
        }

        private void MainWindow_Closing(object sender, CancelEventArgs e)
        {
            if (!ResolvePendingChanges("Hay cambios sin guardar. ¿Quieres guardarlos antes de cerrar ShellEd?"))
            {
                e.Cancel = true;
            }
        }

        private void MainWindow_Closed(object sender, EventArgs e)
        {
            ++previewRequestId;
            modernCatalogCancellation.Cancel();
            packageChangeTimer.Stop();
            packageWatcher?.Dispose();
        }

        private void RunAsAdministrator_Click(object sender, RoutedEventArgs e)
        {
            if (!CanRequestElevation)
            {
                return;
            }

            if (HasPendingChanges)
            {
                MessageBoxResult result = MessageDialog.Show(this,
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
                MessageDialog.Show(this, "No se pudo ejecutar ShellEd como administrador.\n\n" + error.Message,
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

        private void FilePreviewKind_Click(object sender, RoutedEventArgs e)
        {
            SelectFileKind(ReferenceEquals(sender, ExtensionFileContextRadio));
        }

        private void SelectFileKind(bool byExtension)
        {
            bool previousByExtension = previewFileByExtension;
            previewFileByExtension = byExtension;
            if (!SwitchSpecificScope())
            {
                previewFileByExtension = previousByExtension;
                UpdateContextSelectorState(extendedBaseMode, isDesktopContext);
                return;
            }

            useSecondaryMenuType = previewFileByExtension;
            UpdateContextSelectorState(extendedBaseMode, isDesktopContext);
            OnPropertyChanged(nameof(IsExtensionFilePreview));
            OnPropertyChanged(nameof(PreviewHeading));
            RefreshPreviewMenu();
        }

        private void PreviewExtension_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                ApplyPreviewExtension(true);
                e.Handled = true;
            }
        }

        private void PreviewExtension_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            // El posible aviso se muestra cuando termina el cambio de foco.
            Dispatcher.BeginInvoke(new Action(() => ApplyPreviewExtension(false)));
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

            string previousFilePath = previewFilePath;
            previewFilePath = dialog.FileName;
            if (!SelectPreviewExtension(extension))
            {
                previewFilePath = previousFilePath;
                return;
            }

            OnPropertyChanged(nameof(PreviewFilePath));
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

        private void PreviewMenuControl_SelectionRequested(object sender, MenuEntry entry)
        {
            if (entry != null)
            {
                RevealEntry(entry);
                return;
            }

            CloseSubmenu();
            SelectedEntry = null;
        }

        private void PreviewMenuControl_EntryActivated(object sender, EventArgs e)
        {
            OpenSelectedPreviewEntry();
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

            IList<MenuEntry> visibleEntries = sourceCollection.Where(IsEntryShownForOrdering).ToList();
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

        private void AddEntryButton_Click(object sender, RoutedEventArgs e)
        {
            AddEntryButton.ContextMenu.PlacementTarget = AddEntryButton;
            AddEntryButton.ContextMenu.IsOpen = true;
        }

        private void AddEntryMenu_Opened(object sender, RoutedEventArgs e)
        {
            AddMenuItem.Visibility = IsInSubmenu ? Visibility.Collapsed : Visibility.Visible;
        }

        private void AddCommand_Click(object sender, RoutedEventArgs e)
        {
            AddNewEntry(IsModernMenu ? CreateModernEntry("Nueva entrada", MenuEntryKind.Command)
                : new RegistryMenuEntry { Name = "Nueva entrada", Executable = String.Empty });
        }

        private void AddMenu_Click(object sender, RoutedEventArgs e)
        {
            AddNewEntry(IsModernMenu ? CreateModernEntry("Nuevo menú", MenuEntryKind.Menu)
                : new RegistryMenuEntry { Name = "Nuevo menú", Kind = MenuEntryKind.Menu });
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
                string executablePath = QuoteIfNeeded(dialog.FileName);
                string iconPath = dialog.FileName;

                isSelectingExecutable = true;
                try
                {
                    entry.Executable = executablePath;
                    entry.Icon = iconPath;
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
                            entry.Icon = iconPath;
                        }, owner: entry);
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
                    }, owner: entry);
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

        private static string QuoteIfNeeded(string path)
        {
            return path.Any(Char.IsWhiteSpace) && !path.Contains('"') ? "\"" + path + "\"" : path;
        }

        private void ExecutablePath_LostFocus(object sender, RoutedEventArgs e)
        {
            if (SelectedEntry != null)
            {
                string executable = SelectedEntry.Executable?.Trim();
                string original = SelectedEntry.RegistryMetadata?.Locations.FirstOrDefault()?.OriginalExecutable;
                if (SelectedEntry.CanEdit && !String.IsNullOrEmpty(executable)
                    && !String.Equals(executable, original, StringComparison.Ordinal)
                    && File.Exists(Environment.ExpandEnvironmentVariables(executable)))
                {
                    SelectedEntry.Executable = QuoteIfNeeded(executable);
                }
                ShellDisplayResolver.LoadIconAsync(SelectedEntry);
            }
        }

        private void Remove_Click(object sender, RoutedEventArgs e)
        {
            isUpdatingEntry = true;
            isRemovingEntry = true;
            try
            {
                RemoveSelectedEntry();
            }
            finally
            {
                isRemovingEntry = false;
                isUpdatingEntry = false;
            }
        }

        /// <summary>
        /// Quita la entrada también de Windows, sin esperar a guardar. Los cambios pendientes de otras entradas siguen
        /// pendientes, y la copia guardada queda en «Entradas quitadas».
        /// </summary>
        private void RemoveSelectedEntry()
        {
            MenuEntry removed = SelectedEntry;
            if (removed?.CanEdit != true)
            {
                return;
            }

            MenuEntry parent = navigationPath.Count > 0 ? navigationPath[navigationPath.Count - 1] : null;
            bool wasSaved;
            try
            {
                if (removed is OwnModernMenuEntry modern)
                {
                    wasSaved = RemoveSavedModernEntry(modern, parent as OwnModernMenuEntry);
                }
                else
                {
                    wasSaved = removed.RegistryMetadata != null;
                    if (wasSaved) RegistryMenuEntry.Remove(removed, parent, saveGlobally);
                }
            }
            catch (Exception error)
            {
                MessageDialog.Show(this, "No se pudo quitar «" + removed.Name + "».\n\n" + error.Message,
                    "Quitar", MessageBoxButton.OK, MessageBoxImage.Error);
                StatusText = "No se pudo quitar el elemento.";
                return;
            }

            string identity = GetSynchronizedEntryIdentity(removed);
            undoRedoService.Forget((owner, isOrder) => owner is MenuEntry entry
                && (MatchesSynchronizedEntry(entry, removed, identity) || removed.Children.Contains(entry)));
            if (parent != null)
            {
                RemoveOriginalChild(parent, removed);
            }
            GetEditableEntries(removed).Remove(removed);
            SynchronizeSharedEntry(removed, null);
            SelectedEntry = null;
            RefreshModeEntries();
            UpdatePendingChanges();
            StatusText = wasSaved
                ? "«" + removed.Name + "» se ha quitado del menú. Puedes recuperar la versión guardada en «Entradas quitadas»."
                : "«" + removed.Name + "» se ha quitado. No se había guardado en el menú.";
        }
        private void Duplicate_Click(object sender, RoutedEventArgs e)
        {
            DuplicateSelectedEntry();
        }

        private void MoveUp_Click(object sender, RoutedEventArgs e)
        {
            MoveSelected(-1);
        }

        private void MoveDown_Click(object sender, RoutedEventArgs e)
        {
            MoveSelected(1);
        }

        private void ResetChanges_Click(object sender, RoutedEventArgs e)
        {
            if (!HasPendingChanges)
            {
                return;
            }

            MessageBoxResult result = MessageDialog.Show(this,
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
                    reloadedEntries[mode] = new ObservableCollection<MenuEntry>(RegistryMenuEntry.Load(mode, specificScope));
                }
                LoadModernEntries();
            }
            catch (Exception error)
            {
                MessageDialog.Show(this, "No se pudieron volver a cargar los menús.\n\n" + error.Message,
                    "Error al restablecer", MessageBoxButton.OK, MessageBoxImage.Error);
                StatusText = "No se pudieron restablecer los cambios.";
                return;
            }

            foreach (KeyValuePair<MenuEditorMode, ObservableCollection<MenuEntry>> pair in reloadedEntries)
            {
                entriesByMode[pair.Key] = pair.Value;
            }

            extensions.Reset();
            externalCommands.Reset();
            modernPlacements.Clear();
            undoRedoService.Clear();
            SelectedEntry = null;
            SetMode(MenuEditorMode.Extended);
            StatusText = "Cambios restablecidos. No se modificó nada en Windows.";
        }

        private void Extensions_Click(object sender, RoutedEventArgs e)
        {
            if (IsModernMenu)
            {
                var dialog = new ModernHandlersDialog(extendedBaseMode, isDesktopContext,
                    GetModernPreviewExtension(), GetTitledModernCatalogAsync(), extensions) { Owner = this };
                if (dialog.ShowDialog() == true) extensions.Stage(dialog.Handlers, undoRedoService);
                return;
            }

            ShowClassicHandlers();
        }

        private async void ShowClassicHandlers()
        {
            if (isLoadingExtensions) return;
            isLoadingExtensions = true;
            try
            {
                var target = extendedBaseMode;
                bool desktop = isDesktopContext;
                string? extension = extendedBaseMode == MenuEditorMode.File && previewFileByExtension
                    && TryNormalizePreviewExtension(PreviewExtension, out string suffix) ? suffix : null;
                var handlers = extensions.LoadClassic(target, desktop, extension).ToList();
                try
                {
                    // El menú clásico también muestra las extensiones de las aplicaciones modernas.
                    var catalog = await GetTitledModernCatalogAsync();
                    string type = extension ?? GetModernPreviewExtension();
                    handlers.InsertRange(0, extensions.LoadModern(catalog.Entries)
                        .Where(handler => catalog.Entries.Any(entry => entry.ClassId == handler.ClassId && entry.Matches(target, desktop, type))));
                }
                catch (Exception error)
                {
                    StatusText = "No se pudieron leer las extensiones modernas: " + error.Message;
                }

                if (!IsLoaded || target != extendedBaseMode || desktop != isDesktopContext) return;
                var dialog = new ClassicHandlersDialog(handlers)
                {
                    Owner = this,
                    Title = "Extensiones clásicas · " + CurrentContextName(extendedBaseMode) + " " + extension
                };
                if (dialog.ShowDialog() == true)
                {
                    extensions.Stage(handlers, undoRedoService);
                }
            }
            catch (Exception error)
            {
                MessageDialog.Show(this, error.Message, "Extensiones clásicas", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                isLoadingExtensions = false;
            }
        }

        private void ToggleAssociationExtended_Click(object sender, RoutedEventArgs e)
        {
            var entry = SelectedEntry as ExternalCommandMenuEntry;
            var setting = entry?.VisibilitySetting;
            if (setting == null || !entry!.CanShowHide || !setting.CanChangeExtended)
            {
                return;
            }

            bool previous = setting.IsExtended;
            void Apply(bool extended)
            {
                // La vista previa puede haberse vuelto a leer desde el cambio.
                foreach (var item in previewMenuEntries.OfType<ExternalCommandMenuEntry>().Where(item => item.VisibilitySetting == setting).Append(entry)) item.SetExtended(extended);
                PreviewMenuEntries.Refresh();
            }

            Apply(!previous);
            undoRedoService.Record(() => Apply(previous), () => Apply(!previous), owner: entry);
        }

        private void AssociationPosition_Click(object sender, RoutedEventArgs e)
        {
            var entry = SelectedEntry as ExternalCommandMenuEntry;
            var setting = entry?.VisibilitySetting;
            string? position = ((RadioButton)sender).Tag as string;
            if (setting == null || !entry!.CanMove || setting.Position == position)
            {
                return;
            }

            string? previous = setting.Position;
            entry.SetPosition(position);
            undoRedoService.Record(() => entry.SetPosition(previous), () => entry.SetPosition(position), owner: entry);
        }

        private void ToggleVisibility_Click(object sender, RoutedEventArgs e)
        {
            var entry = SelectedEntry;
            var setting = entry?.VisibilitySetting;
            if (setting == null || !entry!.CanShowHide)
            {
                return;
            }

            bool previous = setting.IsHidden;
            setting.SetHidden(!previous);
            undoRedoService.Record(() => setting.SetHidden(previous), () => setting.SetHidden(!previous), owner: entry);
        }

        private void OpenRegistry_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                RegeditLauncher.OpenRegedit();
            }
            catch (Win32Exception error) when (error.NativeErrorCode == 1223)
            {
                // Se canceló el permiso de Windows.
            }
            catch (Exception error)
            {
                MessageDialog.Show(this, "No se pudo abrir el Editor del Registro.\n\n" + error.Message,
                    "Ver registro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CloseSubmenu_Click(object sender, RoutedEventArgs e)
        {
            CloseSubmenu();
        }

        private void RemovedEntries_Click(object sender, RoutedEventArgs e)
        {
            if (!ResolvePendingChanges("Hay cambios sin guardar. ¿Quieres guardarlos antes de ver las entradas quitadas?"))
            {
                return;
            }

            try
            {
                RemovedEntriesDialog dialog = new RemovedEntriesDialog(SupportsModernMenu ? modernMenu : null) { Owner = this };
                dialog.ShowDialog();
                LoadModernEntries();
                ReloadEntriesFromRegistry();
                RefreshPreviewMenu();
                if (dialog.HasRestoredEntries) StatusText = "Entradas recuperadas en el menú.";
            }
            catch (Exception error)
            {
                MessageDialog.Show(this, "No se pudieron consultar las entradas quitadas.\n\n" + error.Message,
                    "Entradas quitadas", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            SettingsDialog dialog = new SettingsDialog(ShowPreviewIcons, SupportsModernMenu ? modernMenu : null) { Owner = this };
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
                MessageDialog.Show(this, "No se pudo guardar la configuración.\n\n" + error.Message,
                    "Error de configuración", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void About_Click(object sender, RoutedEventArgs e)
        {
            string version = typeof(MainWindow).Assembly.GetName().Version?.ToString() ?? "";
            MessageDialog.Show(this, "ShellEd\nEditor de menús contextuales de Windows\nVersión " + version,
                "Acerca de ShellEd", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ShellEd
{
    /// <summary>Historial de cada menú. Dura mientras ShellEd está abierto, también después de guardar.</summary>
    public partial class MainWindow
    {
        private readonly record struct MenuKey(bool IsModern, MenuEditorMode Mode, bool IsDesktop, string Scope);

        private readonly Dictionary<MenuKey, UndoRedoService> histories = new Dictionary<MenuKey, UndoRedoService>();
        private UndoRedoService undoRedoService;

        private MenuKey CurrentMenuKey => new(IsModernMenu, extendedBaseMode, isDesktopContext, specificScope?.ToLowerInvariant());

        public bool CanUndo => undoRedoService?.CanUndo == true;
        public bool CanRedo => undoRedoService?.CanRedo == true;
        public bool HasHistory => CanUndo || CanRedo;

        /// <summary>Pasa al historial del menú que se está editando.</summary>
        private void SelectHistory()
        {
            if (!histories.TryGetValue(CurrentMenuKey, out UndoRedoService history))
            {
                histories[CurrentMenuKey] = history = new UndoRedoService();
                history.StateChanged += UndoRedoService_StateChanged;
            }
            undoRedoService = history;
            NotifyHistory();
        }

        private void NotifyHistory()
        {
            OnPropertyChanged(nameof(CanUndo));
            OnPropertyChanged(nameof(CanRedo));
            OnPropertyChanged(nameof(HasHistory));
        }

        private void UndoRedoService_StateChanged(object sender, EventArgs e)
        {
            if (!ReferenceEquals(sender, undoRedoService)) return;
            NotifyHistory();
            ForgetSharedHistories(undoRedoService.UndoOwner);
            ForgetSharedHistories(undoRedoService.RedoOwner);
            UpdatePendingChanges();
        }

        /// <summary>
        /// Una entrada puede salir en varios menús. Al cambiarla en uno, el historial de los demás ya no vale: deshacerlo
        /// podría pisar el cambio sin que se vea.
        /// </summary>
        private void ForgetSharedHistories(object owner)
        {
            if (owner == null) return;
            foreach (var (key, history) in histories.Where(item => !ReferenceEquals(item.Value, undoRedoService) && item.Value.Texts.Count > 0).ToList())
            {
                if (IsShownIn(owner, key)) history.Clear();
            }
        }

        private bool IsShownIn(object owner, MenuKey menu)
        {
            // Las extensiones que se ocultan pueden salir en cualquier menú, y los ajustes de otras aplicaciones, en los del mismo tipo.
            if (owner is not MenuEntry entry) return true;
            if (!entry.CanEdit) return menu.IsModern == IsModernMenu;
            MenuEntry root = GetMenu(entry) ?? knownEntries.GetValueOrDefault(entry) ?? entry;
            if (root is OwnModernMenuEntry modern)
            {
                string extension = menu.Mode != MenuEditorMode.File ? null
                    : menu.Scope?.Split('\\')[1] ?? System.IO.Path.GetExtension(GetGeneralPreviewFile() ?? string.Empty);
                return menu.IsModern && ModernMenuScope.Matches(modern.Scope, menu.Mode, menu.IsDesktop, extension);
            }
            return !menu.IsModern && IsShownIn(GetScope(root), menu.Mode, menu.Scope);
        }

        private bool IsShownIn(string scope, MenuEditorMode mode, string specific) => IsInScope(scope, mode)
            && (!IsSpecificScope(scope) || string.Equals(scope, specific, StringComparison.OrdinalIgnoreCase));

        private void ClearHistories()
        {
            histories.Clear();
            movedEntries.Clear();
            SelectHistory();
        }

        private void Undo_Click(object sender, RoutedEventArgs e) => UndoLastChange();

        private void Redo_Click(object sender, RoutedEventArgs e) => RedoLastChange();

        private void UndoLastChange()
        {
            if (CanUndo) GoToHistory(undoRedoService.Position - 1);
        }

        private void RedoLastChange()
        {
            if (CanRedo) GoToHistory(undoRedoService.Position + 1);
        }

        /// <summary>Vuelve a un punto del historial y elige el elemento del último cambio que se deshace o rehace.</summary>
        private void GoToHistory(int position)
        {
            UndoRedoService history = undoRedoService;
            bool isUndoing = position < history.Position;
            if (position == history.Position) return;
            string text = history.Texts[isUndoing ? position : position - 1];
            int count = Math.Abs(position - history.Position);
            bool isSingle = count == 1;
            if (isSingle) Reveal(isUndoing ? history.UndoOwner : history.RedoOwner);
            if (!history.Move(position)) return;
            LeaveMissingEntries();
            Reveal(isUndoing ? history.RedoOwner : history.UndoOwner);
            StatusText = (isUndoing ? "Deshecho" : "Rehecho") + (isSingle ? ": " + text : $"s {count} cambios") + "."
                + (HasPendingChanges ? " Guarda el menú para aplicarlo." : " El menú está como lo guardado.");

            void Reveal(object owner)
            {
                if (owner is not MenuEntry entry) return;
                RevealEntry(entry);
                if (!ReferenceEquals(SelectedEntry, entry) && movedEntries.TryGetValue(entry, out MenuEntry original)) RevealEntry(original);
            }
        }

        /// <summary>Sale del submenú abierto y deja de elegir la entrada si al cambiar de punto han dejado de existir.</summary>
        private void LeaveMissingEntries()
        {
            RefreshModeEntries();
            LeaveMissingSubmenu();
            if (SelectedEntry?.CanEdit == true && !CurrentEntries.Contains(SelectedEntry)) SelectedEntry = null;
        }

        /// <summary>Muestra todo el historial del menú, del principio al último cambio, y va al punto que se elija.</summary>
        private void History_Click(object sender, RoutedEventArgs e)
        {
            ContextMenu menu = CreateHistoryMenu();
            menu.PlacementTarget = (UIElement)sender;
            menu.IsOpen = true;
        }

        private ContextMenu CreateHistoryMenu()
        {
            UndoRedoService history = undoRedoService;
            var menu = new ContextMenu { Placement = PlacementMode.Bottom, MaxHeight = 420 };
            foreach (var (text, index) in history.Texts.Prepend("Al abrir el menú").Select((text, index) => (text, index)))
            {
                bool isCurrent = index == history.Position, isSaved = index == history.SavedPosition;
                string mark = isCurrent ? isSaved ? "Ahora · Guardado" : "Ahora" : isSaved ? "Guardado" : null;
                var item = new MenuItem
                {
                    Header = new TextBlock { Text = text, MaxWidth = 340, TextTrimming = TextTrimming.CharacterEllipsis },
                    InputGestureText = mark,
                    FontWeight = isCurrent ? FontWeights.SemiBold : FontWeights.Normal,
                    ToolTip = index > history.Position ? "Deshecho. Elígelo para rehacer hasta aquí." : null
                };
                if (index > history.Position) item.Opacity = 0.6;
                AutomationProperties.SetName(item, text + (mark == null ? null : ". " + mark));
                item.Click += (sender, e) => GoToHistory(index);
                menu.Items.Add(item);
            }

            menu.Items.Add(new Separator());
            var discard = new MenuItem { Header = "Deshacer todo lo que no está guardado", IsEnabled = HasPendingChanges };
            discard.Click += (sender, e) => DiscardFromMenu();
            menu.Items.Add(discard);
            return menu;
        }

        private void DiscardFromMenu()
        {
            // Si se cambió algo después de deshacer lo guardado, estos cambios no se podrían rehacer.
            if (undoRedoService.LosesChangesOnReturn && MessageDialog.Show(this,
                "Los cambios sin guardar de este menú se perderán y no se podrán rehacer. ¿Quieres continuar?",
                "Deshacer cambios", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            DiscardPendingChanges();
            RefreshPreviewMenu();
            StatusText = "El menú está como lo guardado.";
        }

        /// <summary>Elige una entrada y abre antes el submenú que la contiene. Si ya no está, no cambia nada.</summary>
        private void RevealEntry(MenuEntry entry)
        {
            if (entry == null || ReferenceEquals(SelectedEntry, entry)) return;
            IList<MenuEntry> roots = CreateModeEntries(currentMode);
            MenuEntry menu = roots.FirstOrDefault(item => item.Children.Contains(entry));
            if (menu == null && !roots.Contains(entry))
            {
                // La vista previa puede haberse vuelto a leer desde el cambio.
                entry = ShownEntries.FirstOrDefault(item => ReferenceEquals(item, entry)
                    || (entry.VisibilitySetting != null && item.VisibilitySetting == entry.VisibilitySetting)
                    || (entry is ModernMenuEntry other && item is ModernMenuEntry shown && shown.ClassId == other.ClassId));
                if (entry == null) return;
            }

            if (IsClassicMenu && entry.IsExtended) SetExtendedPreview(true);
            if (!ReferenceEquals(navigationPath.LastOrDefault(), menu))
            {
                CloseSubmenu();
                if (menu != null)
                {
                    SelectedEntry = menu;
                    OpenSubmenu();
                }
            }
            SelectedEntry = entry;
        }
    }
}

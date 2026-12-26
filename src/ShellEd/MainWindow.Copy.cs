using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace ShellEd
{
    /// <summary>Copia entradas y menús completos a otro menú contextual.</summary>
    public partial class MainWindow
    {
        private CopyDestination CurrentDestination => new(null, IsModernMenu, extendedBaseMode, isDesktopContext, SpecificExtension);

        private string GetCopyExtension(bool byExtension) =>
            byExtension && TryNormalizePreviewExtension(PreviewExtension, out string extension) ? extension : null;

        public string CopyText => IsModernMenu ? "Copiar al clásico" : "Copiar al moderno";

        private void CopyEntry_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedEntry?.CanEdit != true || (IsClassicMenu && (!EnsureModernSlot() || !EnsureModernCertificate()))) return;
            CopyToOtherType(SelectedEntry);
        }

        /// <summary>
        /// Copia al mismo sitio del otro tipo de menú, dentro del submenú del mismo nombre si también lo tiene. Lo que sale
        /// en todos los archivos sigue haciéndolo, aunque se copie viendo una extensión.
        /// </summary>
        private bool CopyToOtherType(MenuEntry source)
        {
            CopyDestination destination = CurrentDestination with { IsModern = !IsModernMenu, IsForAllFiles = GetExtensions(GetMenu(source) ?? source).Count == 0 };
            string menu = GetMenu(source)?.Name;
            return CopyEntry(source, menu == null ? destination
                : destination with { Menu = GetCopyMenus(destination).FirstOrDefault(entry => entry.Name == menu) });
        }

        /// <summary>Copia a cualquier sitio, por ejemplo de los archivos a las carpetas. Por ahora ningún botón lo abre.</summary>
        private void CopyElsewhere_Click(object sender, RoutedEventArgs e)
        {
            MenuEntry source = SelectedEntry;
            if (source?.CanEdit != true) return;
            var dialog = new CopyEntryDialog(source, CurrentDestination, GetCopyDestinations(), GetCopyMenus, GetCopyBlock) { Owner = this };
            if (dialog.ShowDialog() == true) CopyEntry(source, dialog.Destination);
        }

        private List<CopyDestination> GetCopyDestinations()
        {
            var destinations = new List<CopyDestination>();
            foreach (bool modern in SupportsModernMenu ? new[] { false, true } : new[] { false })
            {
                destinations.Add(new("Todos los archivos", modern, MenuEditorMode.File));
                if (GetCopyExtension(true) is { } extension) destinations.Add(new("Archivos " + extension, modern, MenuEditorMode.File, false, extension));
                destinations.Add(new("Carpetas", modern, MenuEditorMode.Folder));
                destinations.Add(new("Fondo de las carpetas y del Escritorio", modern, MenuEditorMode.Background));
                destinations.Add(new("Solo el Escritorio", modern, MenuEditorMode.Background, true));
            }
            return destinations;
        }

        /// <summary>Submenús propios o editables de un menú. Los de otros menús, como están guardados.</summary>
        private IEnumerable<MenuEntry> GetCopyMenus(CopyDestination destination)
        {
            if (destination.IsSameMenu(CurrentDestination)) return RootEntries.Where(entry => entry.CanEdit && entry.IsMenu);
            if (destination.IsModern)
            {
                return modernEntries.OfType<OwnModernMenuEntry>().Where(entry => entry.IsMenu
                    && ModernMenuScope.Matches(entry.Scope, destination.Mode, destination.IsDesktop, destination.Extension));
            }

            return RegistryMenuEntry.Read(destination.Mode, destination.SpecificScope).Where(entry => !entry.IsExtended)
                .Concat(RegistryMenuEntry.Read(MenuEditorMode.Extended, destination.SpecificScope).Where(entry => IsInExtendedTarget(entry, destination.Mode)))
                .Where(entry => entry.IsMenu);
        }

        private string GetCopyBlock(CopyDestination destination)
        {
            if (!destination.IsModern || destination.Menu != null) return null;
            if (!HasFreeModernSlot) return NoSlotMessage;
            return modernMenu.GetCertificateState() == ModernCertificateState.Missing
                ? "Para copiar al menú moderno, instala o renueva el certificado de ShellEd desde «Configuración»." : null;
        }

        /// <summary>Va al menú de destino y deja allí la copia, elegida y sin guardar.</summary>
        private bool CopyEntry(MenuEntry source, CopyDestination destination)
        {
            string error = GetCopyBlock(destination);
            MenuEntryCopy result = null;
            try
            {
                if (error == null) result = MenuEntryCopy.Create(source, destination);
                error ??= result.Error;
            }
            catch (Exception exception)
            {
                error = exception.Message;
            }
            if (error != null)
            {
                StatusText = "No se pudo copiar la entrada: " + error;
                return false;
            }

            if (!destination.IsSameMenu(CurrentDestination))
            {
                if (!ResolvePendingChanges("copiar a otro menú")) return false;
                OpenDestination(destination);
            }

            // El menú puede haberse vuelto a leer al cambiar.
            MenuEntry menu = destination.Menu == null ? null
                : RootEntries.Contains(destination.Menu) ? destination.Menu : FindByIdentity(RootEntries, GetIdentity(destination.Menu));
            if (destination.Menu != null && menu == null)
            {
                StatusText = "No se ha copiado la entrada porque el submenú elegido ya no existe.";
                return false;
            }

            CloseSubmenu();
            if (menu != null)
            {
                if (menu.IsExtended) SetExtendedPreview(true);
                SelectedEntry = menu;
                OpenSubmenu();
            }

            MenuEntry copy = result.Entry;
            if (CurrentEntries.Any(entry => string.Equals(entry.Name, copy.Name, StringComparison.CurrentCultureIgnoreCase)))
            {
                copy.Name = CreateCopyName(copy.Name, CurrentEntries);
            }
            InsertNewEntry(copy, Describe(source) + " copiado", () => GetEditableEntries(copy).Add(copy));
            LoadModernIcons(copy);
            StatusText = "Copia añadida sin guardar. "
                + (result.Excluded.Count == 0 ? null : $"Elementos que no se han copiado: {result.Excluded.Count}. ")
                + "Revísala y guarda para aplicar el cambio."
                + string.Concat(result.Excluded.Concat(result.Notes).Select(note => "\n• " + note));
            return true;
        }

        private void OpenDestination(CopyDestination destination)
        {
            SetMenuPresentation(destination.IsModern);
            bool byExtension = destination.Extension != null;
            if (byExtension && !string.Equals(destination.Extension, GetCopyExtension(true), StringComparison.OrdinalIgnoreCase))
            {
                SetContextTarget(MenuEditorMode.File, false, false);
                SelectPreviewExtension(destination.Extension);
                return;
            }
            if (destination.Mode == MenuEditorMode.File && extendedBaseMode == MenuEditorMode.File) SelectFileKind(byExtension);
            else SetContextTarget(destination.Mode, destination.IsDesktop, destination.Mode == MenuEditorMode.File ? byExtension : destination.Mode == MenuEditorMode.Background);
        }
    }
}

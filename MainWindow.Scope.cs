using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace ShellEd
{
    /// <summary>Limita una entrada a los archivos de la extensión que se está viendo, o la muestra en todos.</summary>
    public partial class MainWindow
    {
        /// <summary>Extensión del menú que se está editando, o null.</summary>
        private string SpecificExtension => RegistryMenuEntry.GetExtension(specificScope);

        public bool ShowsScope => !IsInSubmenu && SpecificExtension != null && SelectedEntry?.CanEdit == true;
        public bool CanChangeScope => ShowsScope && GetScopeBlock(SelectedEntry) == null;
        public bool IsForAllFiles => ShowsScope && GetExtensions(SelectedEntry).Count == 0;
        public bool IsForExtension => ShowsScope && GetExtensions(SelectedEntry) is { Count: 1 } extensions
            && extensions[0].Equals(SpecificExtension, StringComparison.OrdinalIgnoreCase);
        public string ExtensionScopeText => "Solo archivos " + SpecificExtension;
        public string ScopeNote => ShowsScope ? GetScopeBlock(SelectedEntry) : null;

        /// <summary>Extensiones a las que se limita una entrada del primer nivel. Ninguna, si sale en todos los archivos.</summary>
        private static IReadOnlyList<string> GetExtensions(MenuEntry entry)
        {
            if (entry is OwnModernMenuEntry modern) return modern.Scope.Extensions ?? new List<string>();
            return RegistryMenuEntry.GetExtension(GetScope(entry)) is { } extension ? new[] { extension } : Array.Empty<string>();
        }

        private string GetScopeBlock(MenuEntry entry)
        {
            if (entry is OwnModernMenuEntry) return null;
            MenuEntryRegistryLocation location = entry.RegistryMetadata?.Locations[0];
            if (location != null && !location.IsLegacyShellEd) return "Esta entrada es de otra aplicación: ShellEd no cambia en qué archivos sale.";
            if (location?.HasLocalMachine == true && !saveGlobally) return "Se creó para todo el equipo. Abre ShellEd como administrador para cambiarlo.";
            return RegistryMenuEntry.GetExtension(GetScope(entry)) == null && !RegistryMenuEntry.AllFilesScope.Equals(GetScope(entry), StringComparison.OrdinalIgnoreCase)
                ? "Sale también en las carpetas, así que no se puede limitar a una extensión." : null;
        }

        private void Scope_Click(object sender, RoutedEventArgs e) =>
            SetScope(((FrameworkElement)sender).Tag as string == "Extension" ? SpecificExtension : null);

        /// <summary>Cambia en la simulación los archivos en los que sale la entrada elegida.</summary>
        /// <param name="extension">Única extensión en la que sale, o null para todos los archivos.</param>
        private void SetScope(string extension)
        {
            if (!CanChangeScope || (extension == null ? IsForAllFiles : IsForExtension)) return;
            MenuEntry entry = SelectedEntry;
            Action undo, redo;
            if (entry is OwnModernMenuEntry modern)
            {
                List<string> previous = modern.Scope.Extensions, next = extension == null ? null : new List<string> { extension };
                undo = () => modern.Scope.Extensions = previous;
                redo = () => modern.Scope.Extensions = next;
            }
            else
            {
                var classic = (RegistryMenuEntry)entry;
                string previous = GetScope(classic), next = RegistryMenuEntry.GetExtensionScope(extension);
                undo = () => classic.SetScope(previous);
                redo = () => classic.SetScope(next);
            }

            Apply(redo);
            undoRedoService.Record(Describe(entry) + (extension == null ? " sale en todos los archivos" : " limitado a los archivos " + extension),
                () => Apply(undo), () => Apply(redo), owner: entry);
            StatusText = "Cambios en la simulación. Guarda para aplicar el cambio.";

            void Apply(Action change)
            {
                // Puede dejar de salir en otros menús: su historial tampoco vale ya.
                ForgetSharedHistories(entry);
                change();
                RefreshModeEntries();
                RefreshPreviewLocally();
                NotifyScope();
            }
        }

        private void NotifyScope()
        {
            OnPropertyChanged(nameof(SelectedEntryScope));
            OnPropertyChanged(nameof(ShowsScope));
            OnPropertyChanged(nameof(CanChangeScope));
            OnPropertyChanged(nameof(IsForAllFiles));
            OnPropertyChanged(nameof(IsForExtension));
            OnPropertyChanged(nameof(ExtensionScopeText));
            OnPropertyChanged(nameof(ScopeNote));
        }
    }
}

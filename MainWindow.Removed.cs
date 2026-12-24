using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace ShellEd
{
    /// <summary>Elimina para siempre copias de «Entradas quitadas». Nunca toca lo que hay en los menús.</summary>
    public partial class MainWindow
    {
        private Func<Window, string, bool> confirmDeletion = (owner, text) => MessageDialog.Show(owner, text, "Eliminar definitivamente", MessageBoxButton.YesNo,
            MessageBoxImage.Warning, MessageBoxResult.No, "Eliminar definitivamente", "Cancelar") == MessageBoxResult.Yes;

        /// <summary>Entradas del menú o de su historial que proceden de una copia.</summary>
        private List<MenuEntry> FindUses(RemovedMenuEntry removed) => knownEntries.Keys
            .Where(entry => removed.Id == (entry is OwnModernMenuEntry modern ? modern.RemovedCopy : RegistryMenuEntry.GetRemovedCopy(entry)))
            .Concat(recoveredHere.Where(item => item.Value.Removed.Id == removed.Id).Select(item => item.Key)).ToList();

        /// <summary>Motivo por el que una copia no se puede eliminar ahora, o null.</summary>
        private string GetDeletionBlock(RemovedMenuEntry removed)
        {
            if (removed.IsDisabled && !removed.IsDamaged)
            {
                return "sigue instalada para todo el equipo y solo está oculta para ti. No hay copia que eliminar, y sin esta línea no podrías volver a mostrarla.";
            }
            return HasPendingChanges && FindUses(removed).Count > 0 ? "la usan los cambios sin guardar del menú abierto. Guárdalos o deshazlos antes." : null;
        }

        /// <summary>Se aplica al momento, después de confirmarlo. Devuelve si ha podido cambiar algo.</summary>
        private bool DeleteRemovedCopies(Window owner, IReadOnlyList<RemovedMenuEntry> copies)
        {
            UpdatePendingChanges();
            if (copies.Count == 0 || copies.Any(copy => GetDeletionBlock(copy) != null) || !confirmDeletion(owner, DescribeDeletion(copies))) return false;

            var errors = new List<string>();
            foreach (RemovedMenuEntry copy in copies)
            {
                List<MenuEntry> uses = FindUses(copy);
                try
                {
                    try
                    {
                        CreateAddedLog().Forget(new[] { copy });
                    }
                    catch (Exception)
                    {
                        // El registro es solo una ayuda.
                    }
                    if (copy.IsModern) modernMenu.ForgetRemoved(copy.Id);
                    else RemovedEntryStore.Forget(copy.Id);
                }
                catch (Exception error)
                {
                    errors.Add("• «" + copy.Name + "»: " + error.Message);
                    continue;
                }

                if (uses.Count == 0) continue;
                // Rehacer la devolvería al menú.
                foreach (MenuEntry entry in uses) knownEntries.Remove(entry);
                ClearHistories();
            }
            UpdatePendingChanges();
            if (errors.Count > 0) showSaveErrors("Esto no se ha podido eliminar:\n\n" + string.Join("\n", errors));
            return true;
        }

        private string DescribeDeletion(IReadOnlyList<RemovedMenuEntry> copies)
        {
            var parts = new List<string>
            {
                (copies.Count == 1 ? "¿Quieres eliminar para siempre esta copia?" : $"¿Quieres eliminar para siempre estas {copies.Count} copias?") + "\n\n"
                    + string.Join("\n", copies.Select(DescribeCopy)),
                "Se eliminan al momento y no se podrán recuperar. Lo que tengas ahora en los menús no cambia."
            };

            // Los comandos que se quitaron antes de un menú tienen su propia copia, y para volver a él lo necesitan.
            List<RemovedMenuEntry> kept = RemovedEntryStore.Load().Where(entry => copies.All(copy => copy.Id != entry.Id)).ToList();
            var orphans = kept.Where(entry => copies.Any(copy => !copy.IsModern && !copy.IsDamaged && entry.Path.StartsWith(copy.Path + "\\", StringComparison.OrdinalIgnoreCase)
                && !RegistryMenuEntry.IsInRegistry(copy.Path) && kept.All(other => !other.Path.Equals(copy.Path, StringComparison.OrdinalIgnoreCase)))).ToList();
            if (orphans.Count > 0)
            {
                parts.Add("Sin su menú, estos comandos ya solo se podrán recuperar con «En el menú actual»: " + string.Join(", ", orphans.Select(entry => "«" + entry.Name + "»")) + ".");
            }
            return string.Join("\n\n", parts);

            string DescribeCopy(RemovedMenuEntry copy)
            {
                string[] details = { copy.MenuType.ToLower(), copy.Scope, DescribeContent(copy), "quitada el " + copy.RemovedAt.ToString("dd/MM/yyyy HH:mm") };
                return "• «" + copy.Name + "» (" + string.Join(", ", details.Where(text => text != null)) + ")";
            }
        }

        private string DescribeContent(RemovedMenuEntry copy)
        {
            if (copy.IsDamaged) return null;
            try
            {
                MenuEntry entry = copy.IsModern ? ReadRemovedModern(copy) : RegistryMenuEntry.ReadCopy(copy);
                return entry.IsMenu ? "menú con " + (entry.Children.Count == 1 ? "un elemento" : entry.Children.Count + " elementos") : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace ShellEd
{
    /// <summary>
    /// Guarda en el menú moderno solo los elementos elegidos. El servicio escribe el menú entero, así que de los demás
    /// se vuelve a escribir lo que ya estaba guardado.
    /// </summary>
    internal sealed class ModernMenuChanges
    {
        private readonly ModernMenuService service;
        private readonly IList<OwnModernMenuEntry> entries;

        public ModernMenuChanges(ModernMenuService service, IList<OwnModernMenuEntry> entries)
        {
            this.service = service;
            this.entries = entries;
        }

        /// <summary>El orden del menú es el de los huecos, y el de un submenú, el de su archivo.</summary>
        public static bool IsReordered(IEnumerable<OwnModernMenuEntry> entries) =>
            IsReordered(entries.Where(entry => entry.Slot > 0).Select(entry => entry.Slot));

        public static bool IsMenuReordered(MenuEntry menu) =>
            IsReordered(menu.Children.Cast<OwnModernMenuEntry>().Where(child => child.SavedIndex >= 0).Select(child => child.SavedIndex));

        private static bool IsReordered(IEnumerable<int> positions)
        {
            int previous = -1;
            foreach (int position in positions)
            {
                if (position < previous) return true;
                previous = position;
            }
            return false;
        }

        /// <param name="savesOrder">Indica si se guarda el orden de un menú, o el del primer nivel con null.</param>
        /// <param name="save">Ejecuta la parte que puede tardar.</param>
        public void Save(ICollection<MenuEntry> elements, Func<OwnModernMenuEntry, bool> savesOrder, Action<Action> save, IDictionary<MenuEntry, string> errors)
        {
            var disk = service.Load(out _).ToDictionary(item => item.Slot, item => item.Node);
            if (!disk.Keys.ToHashSet().SetEquals(entries.Where(entry => entry.Slot > 0).Select(entry => entry.Slot))) throw new InvalidOperationException(ChangedMessage);
            foreach (OwnModernMenuEntry entry in entries.Where(entry => entry.Slot > 0)) entry.ReadSavedPlacement();

            // Un comando no se puede guardar sin el menú que lo contiene.
            var saved = entries.Where(entry => elements.Contains(entry) || (entry.Slot == 0 && entry.Children.Any(elements.Contains))).ToHashSet();
            var order = Arrange(entries, entry => entry.Slot > 0 ? entry.Slot : -1, saved.Contains, savesOrder(null));
            var children = order.Where(entry => entry.IsMenu).ToDictionary(entry => entry,
                entry => Arrange(entry.Children.Cast<OwnModernMenuEntry>(), child => child.SavedIndex, elements.Contains, savesOrder(entry)));
            var nodes = order.Select(entry => (entry.Slot, CreateNode(entry, disk.GetValueOrDefault(entry.Slot), saved.Contains(entry), elements, children))).ToList();

            int[] slots = null;
            save(() =>
            {
                service.Save(nodes);
                slots = service.Load(out _).Select(item => item.Slot).ToArray();
            });

            for (int index = 0; index < order.Count; index++)
            {
                OwnModernMenuEntry entry = order[index];
                entry.Slot = slots[index];
                if (saved.Contains(entry)) entry.MarkSaved();
                if (entry.IsMenu)
                {
                    for (int child = 0; child < children[entry].Count; child++)
                    {
                        if (elements.Contains(children[entry][child])) children[entry][child].MarkSaved(child);
                        else children[entry][child].MarkMoved(child);
                    }
                }

                try
                {
                    entry.SavePlacement(saved.Contains(entry));
                }
                catch (Exception error)
                {
                    errors[entry] = error.Message;
                }
            }
        }

        private const string ChangedMessage = "Las entradas han cambiado. Recarga el menú.";

        private static ModernMenuNode CreateNode(OwnModernMenuEntry entry, ModernMenuNode disk, bool isSaved, ICollection<MenuEntry> elements,
            IReadOnlyDictionary<OwnModernMenuEntry, List<OwnModernMenuEntry>> children)
        {
            ModernMenuNode node = isSaved ? entry.ToNode() : disk;
            if (!entry.IsMenu) return node;

            var previous = disk?.Children ?? new List<ModernMenuNode>();
            if (previous.Count != entry.Children.Cast<OwnModernMenuEntry>().Count(child => child.SavedIndex >= 0)) throw new InvalidOperationException(ChangedMessage);
            node.Children = children[entry].Select(child => elements.Contains(child) ? child.ToNode() : previous[child.SavedIndex]).ToList();
            return node;
        }

        /// <summary>Entradas que quedarán guardadas. Si no se guarda el orden, las nuevas van detrás de la que las precede.</summary>
        private static List<OwnModernMenuEntry> Arrange(IEnumerable<OwnModernMenuEntry> current, Func<OwnModernMenuEntry, int> getPosition,
            Func<OwnModernMenuEntry, bool> isSaved, bool savesOrder)
        {
            var kept = current.Where(entry => getPosition(entry) >= 0 || isSaved(entry)).ToList();
            if (savesOrder) return kept;

            var result = kept.Where(entry => getPosition(entry) >= 0).OrderBy(getPosition).ToList();
            for (int index = 0; index < kept.Count; index++)
            {
                if (getPosition(kept[index]) < 0) result.Insert(index == 0 ? 0 : result.IndexOf(kept[index - 1]) + 1, kept[index]);
            }
            return result;
        }
    }
}

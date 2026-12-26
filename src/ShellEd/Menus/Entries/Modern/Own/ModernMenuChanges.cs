using System;
using System.Collections.Generic;
using System.Linq;

namespace ShellEd
{
    /// <summary>
    /// Guarda en el menú moderno los cambios elegidos. El servicio escribe el menú entero, así que de lo que no se guarde
    /// se vuelve a escribir lo que ya había.
    /// </summary>
    internal sealed class ModernMenuChanges
    {
        private readonly ModernMenuService service;
        private readonly IList<OwnModernMenuEntry> entries;

        /// <summary>Entradas guardadas que ya no están en el menú, con el submenú del que se han quitado, o null.</summary>
        private readonly IReadOnlyDictionary<MenuEntry, MenuEntry> removed;

        public ModernMenuChanges(ModernMenuService service, IList<OwnModernMenuEntry> entries, IReadOnlyDictionary<MenuEntry, MenuEntry> removed)
        {
            this.service = service;
            this.entries = entries;
            this.removed = removed;
        }

        private IEnumerable<OwnModernMenuEntry> RemovedRoots => removed.Where(item => item.Value == null).Select(item => (OwnModernMenuEntry)item.Key);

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

        /// <summary>Entradas de estas que otro programa ha cambiado desde que ShellEd las leyó.</summary>
        public List<MenuEntry> FindExternalChanges(ICollection<MenuEntry> elements)
        {
            var disk = ReadSaved();
            var changed = new List<MenuEntry>();
            foreach (OwnModernMenuEntry entry in entries.Concat(RemovedRoots).Where(entry => entry.Slot > 0))
            {
                bool isRemoved = removed.ContainsKey(entry);
                if ((isRemoved || elements.Contains(entry)) && entry.HasExternalChanges(disk[entry.Slot], isRemoved)) changed.Add(entry);
                if (isRemoved || !entry.IsMenu) continue;
                changed.AddRange(entry.Children.Where(elements.Contains).Concat(GetRemovedChildren(entry)).Cast<OwnModernMenuEntry>()
                    .Where(child => child.SavedIndex >= 0 && child.HasExternalChanges(disk[entry.Slot].Children[child.SavedIndex], false)));
            }
            return changed;
        }

        private IEnumerable<OwnModernMenuEntry> GetRemovedChildren(MenuEntry menu) =>
            removed.Where(item => ReferenceEquals(item.Value, menu)).Select(item => (OwnModernMenuEntry)item.Key);

        /// <summary>Lee lo guardado y comprueba que son las entradas que ShellEd conoce.</summary>
        private Dictionary<int, ModernMenuNode> ReadSaved()
        {
            var disk = service.Load(out _).ToDictionary(item => item.Slot, item => item.Node);
            if (!disk.Keys.ToHashSet().SetEquals(entries.Concat(RemovedRoots).Where(entry => entry.Slot > 0).Select(entry => entry.Slot))
                || entries.Any(entry => entry.Slot > 0 && entry.IsMenu && (disk[entry.Slot].Children?.Count ?? 0)
                    != entry.Children.Cast<OwnModernMenuEntry>().Concat(GetRemovedChildren(entry)).Count(child => child.SavedIndex >= 0)))
            {
                throw new InvalidOperationException(ModernMenuService.ChangedMessage);
            }
            return disk;
        }

        /// <param name="elements">Entradas nuevas o cambiadas que se guardan.</param>
        /// <param name="removals">Entradas que se quitan de las que ya no están en el menú.</param>
        /// <param name="savesRootOrder">Indica si se guarda también el orden del primer nivel.</param>
        /// <param name="save">Ejecuta la parte que puede tardar.</param>
        /// <param name="errors">Recibe lo que no se ha podido guardar, si lo demás sí.</param>
        public void Save(ICollection<MenuEntry> elements, ICollection<MenuEntry> removals, bool savesRootOrder, Action<Action> save,
            IDictionary<MenuEntry, string> errors)
        {
            var disk = ReadSaved();
            foreach (OwnModernMenuEntry entry in entries.Where(entry => entry.Slot > 0)) entry.ReadSavedPlacement();

            // Un comando no se puede guardar sin el menú que lo contiene.
            var saved = entries.Where(entry => elements.Contains(entry) || (entry.Slot == 0 && entry.Children.Any(elements.Contains))).ToHashSet();
            var order = Arrange(entries.Concat(RemovedRoots.Where(entry => !removals.Contains(entry))),
                entry => entry.Slot > 0 ? entry.Slot : -1, saved.Contains, savesRootOrder);
            var children = entries.Where(entry => entry.IsMenu && order.Contains(entry)).ToDictionary(entry => entry,
                entry => Arrange(entry.Children.Cast<OwnModernMenuEntry>().Concat(GetRemovedChildren(entry).Where(child => !removals.Contains(child))),
                    child => child.SavedIndex, elements.Contains, true));
            var removedChildren = removals.Where(entry => removed[entry] is OwnModernMenuEntry { Slot: > 0 }).Cast<OwnModernMenuEntry>().ToList();
            var copies = removedChildren.Select(child => CreateCopy(disk[((OwnModernMenuEntry)removed[child]).Slot], child.SavedIndex)).ToList();
            var nodes = order.Select(entry => (entry.Slot, CreateNode(entry, disk.GetValueOrDefault(entry.Slot), saved.Contains(entry), elements, children))).ToList();

            ModernSaveResult result = null;
            save(() => result = service.Save(nodes, copies));

            foreach (OwnModernMenuEntry entry in removals.Where(entry => removed[entry] == null).ToList())
            {
                if (result.Errors.TryGetValue(entry.Slot, out string error))
                {
                    errors[entry] = "No se pudo quitar: " + error;
                    continue;
                }
                entry.MarkRemoved(result.Removed[entry.Slot]);
            }
            for (int index = 0; index < removedChildren.Count; index++) removedChildren[index].MarkRemoved(result.Copies[index]);

            for (int index = 0; index < order.Count; index++)
            {
                OwnModernMenuEntry entry = order[index];
                entry.Slot = result.Slots[index];
                if (saved.Contains(entry)) MarkSaved(entry);
                if (children.TryGetValue(entry, out var content))
                {
                    entry.MarkContentSaved(content.Count);
                    for (int child = 0; child < content.Count; child++)
                    {
                        if (elements.Contains(content[child])) MarkSaved(content[child], child);
                        else content[child].MarkMoved(child);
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

        private void MarkSaved(OwnModernMenuEntry entry, int savedIndex = -1)
        {
            entry.MarkSaved(savedIndex);
            if (entry.RemovedCopy == null) return;
            service.DeleteRemoved(entry.RemovedCopy);
            entry.RemovedCopy = null;
        }

        /// <summary>Copia de un comando quitado, con lo necesario para saber de qué menú era.</summary>
        private static ModernMenuNode CreateCopy(ModernMenuNode menu, int index)
        {
            ModernMenuNode copy = menu.Children[index];
            copy.Places = menu.Places;
            copy.Extensions = menu.Extensions;
            copy.Menu = menu.Title;
            return copy;
        }

        private static ModernMenuNode CreateNode(OwnModernMenuEntry entry, ModernMenuNode disk, bool isSaved, ICollection<MenuEntry> elements,
            IReadOnlyDictionary<OwnModernMenuEntry, List<OwnModernMenuEntry>> children)
        {
            ModernMenuNode node = isSaved ? entry.ToNode() : disk;
            if (!children.TryGetValue(entry, out var content)) return node;
            var previous = disk?.Children;
            node.Children = content.Select(child => elements.Contains(child) ? child.ToNode() : previous[child.SavedIndex]).ToList();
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

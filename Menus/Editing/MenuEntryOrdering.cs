using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace ShellEd
{
    public static class MenuEntryOrdering
    {
        public static bool MoveVisible<T>(ObservableCollection<T> collection, T source,
            int destinationIndex, IList<T> visibleEntries)
        {
            int sourceIndex = visibleEntries.IndexOf(source);
            if (sourceIndex < 0 || destinationIndex < 0 || destinationIndex >= visibleEntries.Count
                || sourceIndex == destinationIndex || visibleEntries.Distinct().Count() != visibleEntries.Count
                || visibleEntries.Any(entry => !collection.Contains(entry)))
            {
                return false;
            }

            List<T> visible = visibleEntries.ToList();
            visible.RemoveAt(sourceIndex);
            visible.Insert(destinationIndex, source);
            HashSet<T> visibleSet = new(visibleEntries);
            List<T> desired = collection.ToList();
            int next = 0;
            for (int index = 0; index < desired.Count; index++)
            {
                if (visibleSet.Contains(desired[index])) desired[index] = visible[next++];
            }

            ApplyOrder(collection, desired);
            return true;
        }

        public static void ApplyOrder<T>(ObservableCollection<T> collection, IList<T> order)
        {
            for (int index = 0; index < order.Count; index++)
            {
                int current = collection.IndexOf(order[index]);
                if (current >= 0 && current != index) collection.Move(current, index);
            }
        }
    }
}

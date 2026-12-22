using System;
using System.Collections.Generic;
using System.Linq;

namespace ShellEd
{
    internal static class StaticVerbOrdering
    {
        private static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;

        internal static List<string> OrderNames(IEnumerable<string> names, string registeredOrder)
        {
            var available = names.OrderBy(name => name, Comparer).ToList();
            var registered = (registeredOrder ?? string.Empty)
                .Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return registered.Where(name => available.Contains(name, Comparer))
                .Concat(available).Distinct(Comparer).ToList();
        }

        internal static string MergeOrder(IEnumerable<string> names, string registeredOrder,
            IList<string> requested, bool keepDefault = true)
        {
            var original = OrderNames(names, registeredOrder);
            var requestedNames = requested.Where(name => original.Contains(name, Comparer))
                .Distinct(Comparer).ToList();
            var slots = new HashSet<string>(requestedNames, Comparer);
            var result = original.ToList();
            int next = 0;
            for (int index = 0; index < result.Count; index++)
            {
                if (slots.Contains(result[index])) result[index] = requestedNames[next++];
            }

            string defaultVerb = (registeredOrder ?? string.Empty)
                .Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (defaultVerb != null && !original.Contains(defaultVerb, Comparer))
            {
                // Un primer valor sin verbo, como «none», indica a Windows que no hay acción predeterminada.
                return string.Join(",", new[] { defaultVerb }.Concat(result));
            }

            if (!keepDefault) return string.Join(",", result);

            defaultVerb = original.FirstOrDefault(name => Comparer.Equals(name, defaultVerb))
                ?? original.FirstOrDefault(name => Comparer.Equals(name, "open")) ?? original.FirstOrDefault();
            if (defaultVerb != null)
            {
                result.RemoveAll(name => Comparer.Equals(name, defaultVerb));
                result.Insert(0, defaultVerb);
            }
            return string.Join(",", result);
        }
    }
}

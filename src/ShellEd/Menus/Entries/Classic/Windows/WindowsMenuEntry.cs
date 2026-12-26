using System.Collections.Generic;
using System.Linq;

namespace ShellEd
{
    public sealed partial class WindowsMenuEntry : MenuEntry
    {
        internal static void MarkExtendedEntries(IList<MenuEntry> entries, IList<MenuEntry> normalEntries)
        {
            var remaining = normalEntries.Where(entry => !entry.IsSeparator).ToList();
            foreach (MenuEntry entry in entries.Where(item => !item.IsSeparator))
            {
                int index = remaining.FindIndex(normal => !string.IsNullOrEmpty(entry.Verb)
                    && string.Equals(entry.Verb, normal.Verb, System.StringComparison.OrdinalIgnoreCase));
                if (index < 0)
                {
                    index = remaining.FindIndex(normal =>
                        string.Equals(entry.Name, normal.Name, System.StringComparison.OrdinalIgnoreCase));
                }

                entry.IsExtended = index < 0;
                if (index >= 0)
                {
                    MenuEntry normal = remaining[index];
                    remaining.RemoveAt(index);
                    MarkExtendedEntries(entry.Children, normal.Children);
                }
            }
        }

        public override bool CanEdit => false;
        public override bool CanShowHide => VisibilitySetting != null;
        public override bool CanMove => false;
        public override bool CanReorder => false;

    }
}

namespace ShellEd
{
    /// <summary>
    /// Limita los menús a un solo nivel de submenú. Los anidados que ya existan se muestran y se conservan,
    /// pero dentro de un submenú no se puede crear, duplicar ni mover otro.
    /// </summary>
    internal static class SubmenuRules
    {
        public static bool CanAdd(MenuEntry entry, bool inSubmenu)
        {
            return !inSubmenu || !entry.IsMenu;
        }

        public static bool CanDuplicate(MenuEntry entry, bool inSubmenu)
        {
            if (entry?.CanEdit != true) return false;
            if (!entry.IsMenu) return true;
            if (inSubmenu) return false;

            // La copia de un menú con submenús crearía otros anidados.
            foreach (MenuEntry child in entry.Children)
            {
                if (child.IsMenu) return false;
            }
            return true;
        }

        public static bool CanReorder(IMenuEntry entry, bool inSubmenu)
        {
            return entry?.CanReorder == true && !(inSubmenu && entry is MenuEntry { IsMenu: true });
        }
    }
}
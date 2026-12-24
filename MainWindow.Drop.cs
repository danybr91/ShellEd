using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace ShellEd
{
    /// <summary>Arrastrar en la vista previa: ordenar, entrar y salir de un submenú, y elegir dónde sale en el moderno.</summary>
    public partial class MainWindow
    {
        /// <summary>Cambio que hace una entrada al soltarla.</summary>
        /// <param name="Menu">Submenú en el que queda, o null si es el primer nivel.</param>
        /// <param name="Placement">Dónde pasa a salir en el menú moderno, o Unknown si no cambia.</param>
        /// <param name="Next">Entrada propia junto a la que se coloca, o null si no se cambia el orden.</param>
        private sealed record DropPlan(MenuEntry Menu, ModernPlacement Placement, MenuEntry Next, bool IsBelow);

        private static bool CanDrag(MenuEntry entry) => entry.CanReorder
            || (entry.IsFromOtherApp && entry is IModernPlacement { Placement: not ModernPlacement.Unknown });

        /// <summary>Calcula lo que haría soltar ahí una entrada, o null si no se puede o no cambia nada.</summary>
        private DropPlan PlanDrop(MenuEntryDrop drop)
        {
            MenuEntry source = drop.Source, menu = null, next = null;
            if (!CanDrag(source)) return null;

            bool isInExtensions;
            if (drop.Position == DropPosition.Inside)
            {
                MenuEntry place = drop.Target ?? drop.Menu;
                isInExtensions = place is ModernSampleEntry { IsHeading: true };
                if (place != null && !isInExtensions)
                {
                    if (!place.CanEdit || !place.IsMenu) return null;
                    menu = place;
                }
            }
            else
            {
                MenuEntry target = drop.Target;
                if (!target.CanReorder && !target.IsFromOtherApp) return null;
                menu = GetMenu(target);
                // Lo de dentro de un menú que no es propio no se puede cambiar.
                if (menu == null && drop.Menu != null && drop.Menu is not ModernSampleEntry) return null;
                if (target.CanReorder) next = target;
                isInExtensions = ModernPreviewComposer.IsInExtensions(target);
            }

            ModernPlacement placement = !IsModernMenu || menu != null || !ModernMenuPreferences.IsSupported ? ModernPlacement.Unknown
                : isInExtensions ? ModernPlacement.Extensions : ModernPlacement.MainMenu;
            bool isMoving = source.CanEdit && !ReferenceEquals(GetMenu(source), menu);
            if (!isMoving && source is IModernPlacement { Placement: var current } && (current == placement || current == ModernPlacement.Unknown))
            {
                placement = ModernPlacement.Unknown;
            }

            var plan = new DropPlan(menu, placement, source.CanEdit ? next : null, drop.Position == DropPosition.Below);
            if (!source.CanEdit) return menu == null && placement != ModernPlacement.Unknown ? plan : null;
            if (menu != null && source.IsMenu) return null;
            return isMoving || placement != ModernPlacement.Unknown || GetDropOrder(source, plan).Index >= 0 ? plan : null;
        }

        /// <summary>Posición que tendría entre las que se ven, o -1 si no cambia.</summary>
        private (int Index, IList<MenuEntry> Visible) GetDropOrder(MenuEntry source, DropPlan plan)
        {
            // En el primer nivel clásico, las normales y las de Mayús se ordenan por separado.
            if (plan.Next == null || (plan.Menu == null && IsClassicMenu && source.IsExtended != plan.Next.IsExtended)) return (-1, null);
            List<MenuEntry> visible = GetEditableEntries(source).Where(entry => IsShownWith(entry, plan.Next)).ToList();
            int from = visible.IndexOf(source), to = visible.IndexOf(plan.Next);
            if (from < 0 || to < 0) return (-1, null);
            if (plan.IsBelow) to++;
            if (from < to) to--;
            return (from == to ? -1 : to, visible);
        }

        private void PreviewMenuControl_MoveRequested(object sender, MenuEntryDrop drop) => DropEntry(drop);

        private bool DropEntry(MenuEntryDrop drop)
        {
            MenuEntry source = drop.Source;
            RevealEntry(source);
            if (PlanDrop(drop) is not { } plan) return false;
            if (source.CanEdit && !ReferenceEquals(GetMenu(source), plan.Menu)) return MoveEntryTo(source, plan.Menu, plan.Next, plan.IsBelow, plan.Placement);

            if (plan.Placement == ModernPlacement.Unknown)
            {
                Order();
            }
            else
            {
                var item = (IModernPlacement)source;
                undoRedoService.Group(DescribePlacement(item, plan.Placement), source, () =>
                {
                    ChangePlacement(item, plan.Placement);
                    Order();
                });
            }
            SelectedEntry = source;
            return true;

            void Order()
            {
                ObservableCollection<MenuEntry> entries = GetEditableEntries(source);
                var (index, visible) = GetDropOrder(source, plan);
                if (index >= 0) ReorderEntry(entries, source, index, visible);
            }
        }

        private void PreviewMenuControl_DropChanged(object sender, MenuEntryDrop drop) => StatusText = drop == null ? string.Empty : DescribeDrop(drop);

        private string DescribeDrop(MenuEntryDrop drop)
        {
            if (drop.Position != DropPosition.Inside) return $"Soltar {(drop.Position == DropPosition.Above ? "encima" : "debajo")} de «{drop.Target.Name}».";
            MenuEntry place = drop.Target ?? drop.Menu;
            return place != null ? $"Soltar dentro de «{place.Name}»." : IsModernMenu ? "Soltar en el menú principal." : "Soltar en el primer nivel del menú.";
        }
    }
}

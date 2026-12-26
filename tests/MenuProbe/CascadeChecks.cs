using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using static ShellEd.Probe.Program;

namespace ShellEd.Probe
{
    /// <summary>Submenús flotantes de la vista previa, en una ventana fuera de la pantalla.</summary>
    internal static class CascadeChecks
    {
        public static void Run()
        {
            using var registry = new TestRegistry();
            var entries = new ObservableCollection<MenuEntry>();
            foreach (string name in Enumerable.Range(1, 20).Select(number => "Comando " + number)) entries.Add(Command(name));
            var first = Menu("Primero", "uno", "dos", "tres");
            var last = Menu("Último", "cuatro", "cinco");
            var empty = Menu("Vacío");
            entries.Insert(1, first);
            entries.Insert(2, empty);
            entries.Insert(12, last);
            var cascade = new MenuCascadeControl { ItemsSource = entries };
            MenuEntry requested = null;
            cascade.SelectionRequested += (sender, entry) =>
            {
                // Lo mismo que hace la ventana principal: al elegir algo de dentro se entra en su submenú.
                requested = entry;
                cascade.OpenMenu = entries.FirstOrDefault(menu => entry != null && menu.Children.Contains(entry));
                cascade.SelectedItem = entry;
            };
            var window = Show(cascade, 392, 480);

            Check("Sin pasar el ratón no hay ninguno abierto", Open(cascade) == "" && !IsShown(cascade, "FirstFlyout"));
            Hover(cascade, 0, first);
            Check("Al pasar el ratón se abre su submenú", Open(cascade) == "Primero" && Names(cascade, "FirstFlyout") == "uno,dos,tres" && requested == null);
            Check("Sale debajo de su entrada y dentro de la vista previa", IsBelow(cascade, first) && IsInside(cascade, "FirstFlyout"));
            Hover(cascade, 1, first.Children[1]);
            Check("Sigue abierto al entrar en él", Open(cascade) == "Primero");
            Hover(cascade, 0, entries[0]);
            Check("Se cierra al pasar a otra entrada", Open(cascade) == "");
            Hover(cascade, 0, empty);
            Check("Un submenú vacío también se enseña", Open(cascade) == "Vacío" && Names(cascade, "FirstFlyout") == "");
            Hover(cascade, 0, last);
            Check("Si debajo no cabe, sale dentro de la vista previa", Open(cascade) == "Último" && IsInside(cascade, "FirstFlyout"));

            Hover(cascade, 0, first);
            cascade.Choose(1, first.Children[1]);
            Pump();
            Check("Al elegir algo de dentro se empieza a editar", requested == first.Children[1] && cascade.OpenMenu == first && first.IsSubmenuOpen);
            Hover(cascade, 0, last);
            Leave(cascade);
            Check("Mientras se edita queda abierto, aunque el ratón salga o pase por otro", Open(cascade) == "Primero");
            int updates = 0;
            var flyout = (MenuPreviewControl)cascade.FindName("FirstFlyout");
            flyout.IsVisibleChanged += (sender, e) => updates++;
            var added = Command("seis");
            first.Children.Add(added);
            cascade.SelectedItem = added;
            Pump();
            first.Children.Move(3, 0);
            entries.Move(1, 3);
            Pump();
            Check("Al añadir u ordenar no se cierra ni parpadea", updates == 0 && Names(cascade, "FirstFlyout") == "seis,uno,dos,tres" && IsBelow(cascade, first));
            cascade.Choose(0, entries[0]);
            Pump();
            Check("Al elegir algo del primer nivel se cierra", Open(cascade) == "" && requested == entries[0] && cascade.OpenMenu == null);

            cascade.Choose(0, first);
            Pump();
            Check("Con la flecha derecha se entra en el primer elemento", cascade.HandleKey(0, Key.Right) && requested == first.Children[0] && Pumped(cascade) == "Primero");
            Check("Con la izquierda se vuelve al menú", cascade.HandleKey(1, Key.Left) && requested == first && Pumped(cascade) == "");
            cascade.HandleKey(0, Key.Enter);
            Check("Intro también entra, y Escape sale", requested == first.Children[0] && cascade.HandleKey(1, Key.Escape) && requested == first && Pumped(cascade) == "");
            Check("En un comando, las flechas no hacen nada", !HandleKeyOn(cascade, entries[0], Key.Right) && !cascade.HandleKey(0, Key.Left));
            bool activated = false;
            cascade.EntryActivated += (sender, e) => activated = true;
            Check("En un menú vacío, Intro lo abre para añadir", HandleKeyOn(cascade, empty, Key.Enter) && activated);
            window.Close();

            RunDrag();
            RunModern();
        }

        private static void RunModern()
        {
            using var folder = new TestFolder();
            ModernPreviewChecks.SetPreference("ShowExtensions", 1);
            var context = new ModernServiceChecks.Context(folder.Path);
            context.Service.InstallCertificate(null, CancellationToken.None);
            var driver = ModernEditorChecks.CreateDriver(context);
            driver.Call("AddMenu_Click", null, null);
            driver.Window.SelectedEntry.Name = "Mío";
            driver.Open("Mío");
            driver.Call("AddCommand_Click", null, null);
            driver.Window.SelectedEntry.Name = "Dentro";
            driver.Call("CloseSubmenu");
            var own = driver.Find("Mío");
            var composer = new ModernPreviewComposer();
            var other = new ModernMenuEntry("Otra", "Abrir con Otra", "*", "{1}", ModernPreviewChecks.Family);
            var root = composer.Compose(new[] { other }, new[] { own }, MenuEditorMode.File, false, ".txt");
            var group = root.Single(entry => entry.Name == ModernPreviewComposer.ExtensionsTitle);
            var cascade = new MenuCascadeControl { ItemsSource = root, IsModern = true, SelectedItem = own };
            var window = Show(cascade, 392, 600);
            Check("«Extensiones de aplicaciones» queda abierto al editar una de sus entradas", Open(cascade) == group.Name && Names(cascade, "FirstFlyout").Contains("Mío"));
            cascade.OpenMenu = own;
            cascade.SelectedItem = own.Children[0];
            Pump();
            Check("Y también el submenú propio que está dentro", Open(cascade) == group.Name + ",Mío" && Names(cascade, "SecondFlyout") == "Dentro"
                && IsInside(cascade, "FirstFlyout") && IsInside(cascade, "SecondFlyout"));
            cascade.OpenMenu = null;
            cascade.SelectedItem = null;
            Pump();
            Hover(cascade, 0, group);
            Hover(cascade, 1, own);
            Check("Con el ratón se abren los dos niveles", Open(cascade) == group.Name + ",Mío");
            Leave(cascade);
            Check("Y se cierran al salir", Open(cascade) == "");
            Check("El grupo se alcanza con el teclado, pero no se edita", group.IsInteractive && !group.IsSelectable && !group.CanEdit);
            window.Close();
            driver.ClearHistory();
        }

        /// <summary>Al arrastrar, el centro de un submenú es «dentro» y los bordes son «encima» y «debajo».</summary>
        private static void RunDrag()
        {
            var entries = new ObservableCollection<MenuEntry> { Command("A"), Menu("M", "uno", "dos"), Command("B"), Menu("Vacío") };
            var (a, menu, b, empty) = (entries[0], entries[1], entries[2], entries[3]);
            string shown = null;
            var cascade = new MenuCascadeControl { ItemsSource = entries, CanDrag = entry => true,
                CanDrop = drop => drop.Position != DropPosition.Inside || (drop.Target?.IsMenu ?? drop.Menu != null) };
            cascade.DropChanged += (sender, drop) => shown = drop == null ? null : drop.Position + " " + (drop.Target ?? drop.Menu).Name;
            var window = Show(cascade, 392, 400);
            var root = (MenuPreviewControl)cascade.FindName("RootMenu");
            var flyout = (MenuPreviewControl)cascade.FindName("FirstFlyout");
            var list = (ListBox)root.FindName("MenuList");
            Point At(MenuEntry entry, double offset)
            {
                Rect bounds = root.GetBounds(entry, root).Value;
                return root.TranslatePoint(new Point(bounds.Left + 10, bounds.Top + bounds.Height * offset), list);
            }

            root.DragOver(a, At(menu, 0.5));
            Check("En el centro de un submenú se suelta dentro, y se marca la fila", shown == "Inside M" && menu.DropPosition == DropPosition.Inside);
            root.DragOver(a, At(menu, 0.1));
            Check("En su borde de arriba, encima", shown == "Above M" && menu.DropPosition == DropPosition.Above);
            root.DragOver(a, At(menu, 0.9));
            Check("Y en el de abajo, debajo", shown == "Below M" && menu.DropPosition == DropPosition.Below);
            root.DragOver(a, At(b, 0.4));
            Check("En un comando solo encima o debajo, y la marca anterior se quita", shown == "Above B" && menu.DropPosition == null && b.DropPosition == DropPosition.Above);
            Check("Sobre sí misma no se suelta", root.DragOver(a, At(a, 0.5)) == null && shown == null && b.DropPosition == null);

            root.DragOver(b, At(menu, 0.5));
            cascade.ApplyHover();
            Pump();
            Check("Al detenerse sobre un submenú, se abre", Open(cascade) == "M" && flyout.Menu == menu);
            root.DragOver(b, At(empty, 0.5));
            cascade.ApplyHover();
            Pump();
            var area = (FrameworkElement)flyout.FindName("DropArea");
            Check("Un submenú vacío admite soltar en cualquier punto, y se marca entero", flyout.DragOver(b, new Point(20, 8)) is { Target: null } drop && drop.Menu == empty
                && area.Visibility == Visibility.Visible);

            MenuEntryDrop moved = null;
            cascade.MoveRequested += (sender, e) => moved = e;
            typeof(MenuCascadeControl).GetField("dropped", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(cascade, new MenuEntryDrop(b, null, empty, DropPosition.Inside));
            Call(cascade, "EndDrag");
            Check("Al terminar se pide el cambio una vez y no queda ninguna marca", moved?.Source == b && shown == null && area.Visibility == Visibility.Collapsed);
            moved = null;
            Call(cascade, "EndDrag");
            Check("Si se cancela, no se pide nada", moved == null);
            window.Close();
        }

        private static Window Show(MenuCascadeControl cascade, double width, double height)
        {
            var window = new Window
            {
                Content = cascade, SizeToContent = SizeToContent.Manual, Width = width, Height = height, WindowStyle = WindowStyle.None,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = 0, ShowInTaskbar = false, ShowActivated = false
            };
            window.Show();
            Pump();
            return window;
        }

        private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

        private static string Pumped(MenuCascadeControl cascade)
        {
            Pump();
            return Open(cascade);
        }

        private static void Hover(MenuCascadeControl cascade, int level, MenuEntry entry)
        {
            Call(cascade, "Hover", level, entry);
            cascade.ApplyHover();
            Pump();
        }

        private static void Leave(MenuCascadeControl cascade)
        {
            Call(cascade, "Area_MouseLeave", null, null);
            cascade.ApplyHover();
            Pump();
        }

        private static void Call(MenuCascadeControl cascade, string method, params object[] arguments) =>
            typeof(MenuCascadeControl).GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(cascade, arguments);

        private static bool HandleKeyOn(MenuCascadeControl cascade, MenuEntry entry, Key key)
        {
            cascade.Choose(0, entry);
            Pump();
            ((MenuPreviewControl)cascade.FindName("RootMenu")).FocusEntry(entry);
            return cascade.HandleKey(0, key);
        }

        private static string Open(MenuCascadeControl cascade) => string.Join(",", cascade.OpenPath.Select(menu => menu.Name));

        private static bool IsShown(MenuCascadeControl cascade, string flyout) => ((UIElement)cascade.FindName(flyout)).IsVisible;

        private static string Names(MenuCascadeControl cascade, string flyout) =>
            string.Join(",", ((MenuPreviewControl)cascade.FindName(flyout)).ItemsSource.Cast<MenuEntry>().Select(entry => entry.Name));

        private static Rect Bounds(MenuCascadeControl cascade, string flyout)
        {
            var control = (FrameworkElement)cascade.FindName(flyout);
            return control.TransformToAncestor(cascade).TransformBounds(new Rect(control.RenderSize));
        }

        private static bool IsInside(MenuCascadeControl cascade, string flyout) =>
            IsShown(cascade, flyout) && new Rect(-0.5, -0.5, cascade.ActualWidth + 1, cascade.ActualHeight + 1).Contains(Bounds(cascade, flyout));

        private static bool IsBelow(MenuCascadeControl cascade, MenuEntry menu) =>
            ((MenuPreviewControl)cascade.FindName("RootMenu")).GetBounds(menu, cascade) is Rect anchor && Math.Abs(anchor.Bottom - Bounds(cascade, "FirstFlyout").Top) < 2;

        private static MenuEntry Command(string name) => new RegistryMenuEntry { Name = name, Executable = "notepad.exe" };

        private static MenuEntry Menu(string name, params string[] children)
        {
            var menu = new RegistryMenuEntry { Name = name, Kind = MenuEntryKind.Menu };
            foreach (string child in children) menu.Children.Add(Command(child));
            return menu;
        }
    }
}

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace ShellEd
{
    /// <summary>
    /// Vista previa del menú con sus submenús flotantes. Se abren al pasar el ratón o con el teclado, y el del elemento
    /// que se está editando queda siempre abierto. Se dibujan dentro de la vista previa, así que no salen de la ventana.
    /// </summary>
    public partial class MenuCascadeControl : UserControl
    {
        public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
            nameof(ItemsSource), typeof(IEnumerable), typeof(MenuCascadeControl), new PropertyMetadata(null));

        public static readonly DependencyProperty SelectedItemProperty = DependencyProperty.Register(
            nameof(SelectedItem), typeof(MenuEntry), typeof(MenuCascadeControl), new PropertyMetadata(null, SelectionChanged));

        public static readonly DependencyProperty OpenMenuProperty = DependencyProperty.Register(
            nameof(OpenMenu), typeof(MenuEntry), typeof(MenuCascadeControl), new PropertyMetadata(null, StateChanged));

        public static readonly DependencyProperty ShowIconsProperty = DependencyProperty.Register(
            nameof(ShowIcons), typeof(bool), typeof(MenuCascadeControl), new PropertyMetadata(false));

        public static readonly DependencyProperty ShowExtendedProperty = DependencyProperty.Register(
            nameof(ShowExtended), typeof(bool), typeof(MenuCascadeControl), new PropertyMetadata(true, ShowExtendedChanged));

        public static readonly DependencyProperty IsModernProperty = DependencyProperty.Register(
            nameof(IsModern), typeof(bool), typeof(MenuCascadeControl), new PropertyMetadata(false));

        private readonly MenuPreviewControl[] levels;
        private readonly DispatcherTimer hoverTimer = new DispatcherTimer();

        /// <summary>Submenús abiertos ahora, del primero al más interior.</summary>
        private List<MenuEntry> open = new List<MenuEntry>();

        /// <summary>Submenús abiertos con el ratón o el teclado, sin estar editando su contenido.</summary>
        private List<MenuEntry> hovered = new List<MenuEntry>();
        private List<MenuEntry> nextHovered;

        /// <summary>«Extensiones de aplicaciones» cuando está elegido con el teclado: no es una entrada que se pueda editar.</summary>
        private MenuEntry focusedGroup;
        private bool isUpdatePending;
        private MenuEntryDrop dropped;

        public MenuCascadeControl()
        {
            InitializeComponent();
            levels = new[] { RootMenu, FirstFlyout, SecondFlyout };
            hoverTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(SystemParameters.MenuShowDelay, 100, 400));
            hoverTimer.Tick += (sender, e) => ApplyHover();
            for (int index = 0; index < levels.Length; index++)
            {
                int level = index;
                levels[level].EntryHovered += (sender, entry) => Hover(level, entry);
                levels[level].EntryChosen += (sender, entry) => Choose(level, entry);
                levels[level].KeyRequested += (sender, e) => e.Handled = HandleKey(level, e.Key);
                levels[level].EntryActivated += (sender, e) => EntryActivated?.Invoke(this, e);
                levels[level].CanDrag = entry => CanDrag?.Invoke(entry) == true;
                levels[level].CanDrop = drop => CanDrop?.Invoke(drop) == true;
                levels[level].DropChanged += (sender, drop) => DropChanged?.Invoke(this, drop);
                levels[level].Dropped += (sender, drop) => dropped = drop;
                levels[level].DragEnded += (sender, e) => EndDrag();
                levels[level].ItemsChanged += (sender, e) => ScheduleUpdate();
            }
            Unloaded += (sender, e) => hoverTimer.Stop();
        }

        public event EventHandler EntryActivated;

        /// <summary>Se ha soltado una entrada. Llega cuando ya ha terminado de arrastrarse.</summary>
        public event EventHandler<MenuEntryDrop> MoveRequested;

        /// <summary>Lo que pasaría al soltar ahora, o null si no se puede.</summary>
        internal event EventHandler<MenuEntryDrop> DropChanged;
        internal Func<MenuEntry, bool> CanDrag { get; set; }
        internal Func<MenuEntryDrop, bool> CanDrop { get; set; }

        /// <summary>Se ha elegido una entrada, en el menú o en un submenú, o ninguna si es null.</summary>
        public event EventHandler<MenuEntry> SelectionRequested;

        public IEnumerable ItemsSource
        {
            get { return (IEnumerable)GetValue(ItemsSourceProperty); }
            set { SetValue(ItemsSourceProperty, value); }
        }

        public MenuEntry SelectedItem
        {
            get { return (MenuEntry)GetValue(SelectedItemProperty); }
            set { SetValue(SelectedItemProperty, value); }
        }

        /// <summary>Submenú cuyo contenido se está editando, o null en el primer nivel.</summary>
        public MenuEntry OpenMenu
        {
            get { return (MenuEntry)GetValue(OpenMenuProperty); }
            set { SetValue(OpenMenuProperty, value); }
        }

        public bool ShowIcons
        {
            get { return (bool)GetValue(ShowIconsProperty); }
            set { SetValue(ShowIconsProperty, value); }
        }

        public bool ShowExtended
        {
            get { return (bool)GetValue(ShowExtendedProperty); }
            set { SetValue(ShowExtendedProperty, value); }
        }

        /// <summary>Dibuja el menú con el aspecto del moderno.</summary>
        public bool IsModern
        {
            get { return (bool)GetValue(IsModernProperty); }
            set { SetValue(IsModernProperty, value); }
        }

        internal IReadOnlyList<MenuEntry> OpenPath => open;

        private static void StateChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        {
            ((MenuCascadeControl)sender).ScheduleUpdate();
        }

        private static void SelectionChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        {
            var control = (MenuCascadeControl)sender;
            if (e.NewValue != null) control.focusedGroup = null;
            control.ScheduleUpdate();
        }

        private static void ShowExtendedChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        {
            var control = (MenuCascadeControl)sender;
            foreach (MenuPreviewControl flyout in control.levels.Skip(1)) (flyout.ItemsSource as ListCollectionView)?.Refresh();
            control.ScheduleUpdate();
        }

        /// <summary>Junta varios cambios seguidos en una sola actualización, antes de que se dibuje nada.</summary>
        private void ScheduleUpdate()
        {
            if (isUpdatePending) return;
            isUpdatePending = true;
            Dispatcher.BeginInvoke(DispatcherPriority.DataBind, new Action(Update));
        }

        internal void Update()
        {
            isUpdatePending = false;
            List<MenuEntry> pinned = GetPinnedPath();
            List<MenuEntry> path = hovered.Count > pinned.Count && hovered.Take(pinned.Count).SequenceEqual(pinned) ? hovered : pinned;
            path = path.TakeWhile((menu, index) => HasFlyout(menu)
                && (index == 0 ? GetRootEntries().Contains(menu) : path[index - 1].Children.Contains(menu))).Take(levels.Length - 1).ToList();

            foreach (MenuEntry menu in open.Except(path)) menu.IsSubmenuOpen = false;
            foreach (MenuEntry menu in path) menu.IsSubmenuOpen = true;
            bool hasChanged = !path.SequenceEqual(open);
            open = path;
            for (int level = 1; level < levels.Length; level++) ShowFlyout(level, level <= open.Count ? open[level - 1] : null, hasChanged);
            foreach (MenuPreviewControl list in levels) list.Select(SelectedItem ?? focusedGroup);
        }

        private IEnumerable<MenuEntry> GetRootEntries() => ItemsSource?.Cast<MenuEntry>() ?? Enumerable.Empty<MenuEntry>();

        private static bool HasFlyout(MenuEntry entry) => entry != null && (entry.Children.Count > 0 || (entry.IsMenu && entry.CanEdit));

        /// <summary>Submenús que no se pueden cerrar, porque se está editando algo de dentro.</summary>
        private List<MenuEntry> GetPinnedPath()
        {
            if (OpenMenu != null) return FindPath(OpenMenu)?.Append(OpenMenu).ToList() ?? new List<MenuEntry>();
            return FindPath(SelectedItem) ?? new List<MenuEntry>();
        }

        /// <summary>Submenús que hay que abrir para ver una entrada, o null si no está.</summary>
        private List<MenuEntry> FindPath(MenuEntry entry)
        {
            if (entry == null) return null;
            var roots = GetRootEntries().ToList();
            if (roots.Contains(entry)) return new List<MenuEntry>();
            foreach (MenuEntry menu in roots.Where(HasFlyout))
            {
                if (menu.Children.Contains(entry)) return new List<MenuEntry> { menu };
                MenuEntry inner = menu.Children.FirstOrDefault(child => child.Children.Contains(entry));
                if (inner != null) return new List<MenuEntry> { menu, inner };
            }
            return null;
        }

        private void EndDrag()
        {
            foreach (MenuPreviewControl level in levels) level.ShowDrop(null);
            MenuEntryDrop drop = dropped;
            dropped = null;
            if (drop != null) MoveRequested?.Invoke(this, drop);
        }

        private void ShowFlyout(int level, MenuEntry menu, bool hasChanged)
        {
            MenuPreviewControl flyout = levels[level];
            if (menu == null)
            {
                flyout.Visibility = Visibility.Collapsed;
                flyout.ItemsSource = null;
                flyout.Menu = null;
                return;
            }

            if (!ReferenceEquals(flyout.Menu, menu))
            {
                flyout.Menu = menu;
                flyout.ItemsSource = new ListCollectionView(menu.Children)
                {
                    Filter = item => ShowExtended || !((MenuEntry)item).IsExtended
                };
            }
            if (hasChanged) levels[level - 1].ScrollIntoView(menu);
            flyout.Visibility = Visibility.Visible;
            PlaceFlyout(level);
        }

        /// <summary>Lo coloca debajo de la entrada que lo abre, o encima si no cabe, y siempre dentro de la vista previa.</summary>
        private void PlaceFlyout(int level)
        {
            MenuPreviewControl flyout = levels[level];
            if (flyout.Visibility != Visibility.Visible || Area.ActualHeight <= 0) return;

            double left = Math.Round(Area.ActualWidth * (level == 1 ? 0.3 : 0.48));
            flyout.Width = Math.Max(0, Area.ActualWidth - left);
            flyout.MaxHeight = Area.ActualHeight;
            flyout.Measure(new Size(Area.ActualWidth, Area.ActualHeight));
            double height = flyout.DesiredSize.Height - flyout.Margin.Top;
            double top = flyout.Margin.Top;
            if (levels[level - 1].GetBounds(flyout.Menu, Area) is Rect anchor)
            {
                top = anchor.Bottom + height <= Area.ActualHeight ? anchor.Bottom
                    : anchor.Top - height >= 0 ? anchor.Top - height : Area.ActualHeight - height;
            }
            top = Math.Max(0, Math.Min(top, Area.ActualHeight - height));
            var margin = new Thickness(left, top, 0, 0);
            if (flyout.Margin != margin) flyout.Margin = margin;
        }

        private void Area_SizeChanged(object sender, SizeChangedEventArgs e) => ScheduleUpdate();

        private void Area_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (e.VerticalChange == 0 && e.ExtentHeightChange == 0) return;
            for (int level = 1; level < levels.Length; level++) PlaceFlyout(level);
        }

        private void Hover(int level, MenuEntry entry)
        {
            List<MenuEntry> path = open.Take(level).ToList();
            if (HasFlyout(entry)) path.Add(entry);
            SetNextHover(path);
        }

        private void Area_MouseLeave(object sender, MouseEventArgs e) => SetNextHover(new List<MenuEntry>());

        /// <summary>Espera un poco antes de cambiar, para poder llegar al submenú pasando por encima de otras entradas.</summary>
        private void SetNextHover(List<MenuEntry> path)
        {
            if (nextHovered != null && nextHovered.SequenceEqual(path)) return;
            hoverTimer.Stop();
            nextHovered = path;
            if (!path.SequenceEqual(hovered)) hoverTimer.Start();
        }

        internal void ApplyHover()
        {
            hoverTimer.Stop();
            if (nextHovered != null) hovered = nextHovered;
            nextHovered = null;
            Update();
        }

        /// <summary>Elige una entrada. Un menú se despliega al hacer clic en él.</summary>
        internal void Choose(int level, MenuEntry entry, bool opens = false)
        {
            List<MenuEntry> path = open.Take(level).ToList();
            if (HasFlyout(entry) && (opens || Mouse.LeftButton == MouseButtonState.Pressed)) path.Add(entry);
            hoverTimer.Stop();
            nextHovered = null;
            hovered = path;
            focusedGroup = entry.IsSelectable ? null : entry;
            SelectionRequested?.Invoke(this, focusedGroup == null ? entry : null);
            Update();
        }

        internal bool HandleKey(int level, Key key)
        {
            MenuEntry entry = levels[level].FocusedEntry;
            switch (key)
            {
                case Key.Right when entry?.Children.Count > 0:
                case Key.Enter when entry?.Children.Count > 0:
                    if (level + 1 >= levels.Length) return false;
                    Choose(level, entry, true);
                    MenuEntry first = levels[level + 1].FirstEntry;
                    if (first == null) return true;
                    if (first.CanEdit || first.IsFromOtherApp) Choose(level + 1, first);
                    levels[level + 1].FocusEntry(first);
                    return true;
                case Key.Right:
                case Key.Enter:
                    if (!HasFlyout(entry)) return false;
                    EntryActivated?.Invoke(this, EventArgs.Empty);
                    return true;
                case Key.Left when level > 0:
                case Key.Escape when level > 0:
                    MenuEntry menu = open[level - 1];
                    Choose(level - 1, menu);
                    levels[level - 1].FocusEntry(menu);
                    return true;
                case Key.Escape when open.Count > 0 && GetPinnedPath().Count == 0:
                    hovered = new List<MenuEntry>();
                    Update();
                    return true;
                default:
                    return false;
            }
        }
    }
}

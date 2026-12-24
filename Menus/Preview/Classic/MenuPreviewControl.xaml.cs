using System;
using System.Collections;
using System.Collections.Specialized;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace ShellEd
{
    /// <summary>Muestra un nivel del menú contextual y gestiona sus interacciones visuales.</summary>
    public partial class MenuPreviewControl : UserControl
    {
        public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
            nameof(ItemsSource), typeof(IEnumerable), typeof(MenuPreviewControl), new PropertyMetadata(null));

        public static readonly DependencyProperty EmptyTextProperty = DependencyProperty.Register(
            nameof(EmptyText), typeof(string), typeof(MenuPreviewControl), new PropertyMetadata(null));

        public static readonly DependencyProperty ShowIconsProperty = DependencyProperty.Register(
            nameof(ShowIcons), typeof(bool), typeof(MenuPreviewControl), new PropertyMetadata(false));

        public static readonly DependencyProperty IsModernProperty = DependencyProperty.Register(
            nameof(IsModern), typeof(bool), typeof(MenuPreviewControl), new PropertyMetadata(false));

        private Point dragStartPoint;
        private MenuEntry? dragCandidate;
        private MenuEntryDrop? currentDrop;
        private MenuEntry? hoveredEntry;
        private bool isSelecting;

        public MenuPreviewControl()
        {
            InitializeComponent();
            ((INotifyCollectionChanged)MenuList.Items).CollectionChanged += (sender, e) => ItemsChanged?.Invoke(this, EventArgs.Empty);
            MouseLeave += (sender, e) => hoveredEntry = null;
        }
        public event EventHandler? EntryActivated;

        /// <summary>Ha terminado de arrastrarse una entrada de este nivel, se haya soltado o no.</summary>
        internal event EventHandler? DragEnded;

        /// <summary>Lo que pasaría al soltar aquí ha cambiado; null si no se puede.</summary>
        internal event EventHandler<MenuEntryDrop?>? DropChanged;

        /// <summary>Se ha soltado una entrada en este nivel.</summary>
        internal event EventHandler<MenuEntryDrop>? Dropped;

        /// <summary>Indica si se puede arrastrar una entrada, y dónde se puede soltar.</summary>
        internal Func<MenuEntry, bool>? CanDrag { get; set; }
        internal Func<MenuEntryDrop, bool>? CanDrop { get; set; }

        /// <summary>Menú cuyo contenido se muestra, o null si es el primer nivel.</summary>
        internal MenuEntry? Menu { get; set; }
        internal event EventHandler? ItemsChanged;

        /// <summary>El ratón ha pasado a otra entrada.</summary>
        internal event EventHandler<MenuEntry>? EntryHovered;

        /// <summary>La persona ha elegido una entrada.</summary>
        internal event EventHandler<MenuEntry>? EntryChosen;

        /// <summary>Se ha pulsado una tecla que abre o cierra submenús.</summary>
        internal event EventHandler<KeyEventArgs>? KeyRequested;
        public IEnumerable? ItemsSource
        {
            get { return (IEnumerable?)GetValue(ItemsSourceProperty); }
            set { SetValue(ItemsSourceProperty, value); }
        }

        /// <summary>Texto que se muestra si no hay entradas.</summary>
        public string? EmptyText
        {
            get { return (string?)GetValue(EmptyTextProperty); }
            set { SetValue(EmptyTextProperty, value); }
        }

        internal MenuEntry? FocusedEntry => (Keyboard.FocusedElement is ListBoxItem item && MenuList.ItemContainerGenerator.IndexFromContainer(item) >= 0
            ? item.DataContext : MenuList.SelectedItem) as MenuEntry;

        internal MenuEntry? FirstEntry => MenuList.Items.Cast<MenuEntry>().FirstOrDefault(entry => entry.IsInteractive);

        /// <summary>Marca la entrada elegida, o ninguna si no está en este nivel.</summary>
        internal void Select(MenuEntry? entry)
        {
            isSelecting = true;
            try
            {
                MenuList.SelectedItem = entry != null && MenuList.Items.Contains(entry) ? entry : null;
            }
            finally
            {
                isSelecting = false;
            }
        }

        internal void ScrollIntoView(MenuEntry entry) => MenuList.ScrollIntoView(entry);

        internal void FocusEntry(MenuEntry entry)
        {
            MenuList.ScrollIntoView(entry);
            MenuList.UpdateLayout();
            (MenuList.ItemContainerGenerator.ContainerFromItem(entry) as ListBoxItem)?.Focus();
        }

        /// <summary>Sitio que ocupa una entrada, o null si no se ve.</summary>
        internal Rect? GetBounds(MenuEntry entry, Visual area)
        {
            MenuList.UpdateLayout();
            return MenuList.ItemContainerGenerator.ContainerFromItem(entry) is ListBoxItem { IsVisible: true } item
                ? item.TransformToAncestor(area).TransformBounds(new Rect(item.RenderSize)) : null;
        }

        public bool ShowIcons
        {
            get { return (bool)GetValue(ShowIconsProperty); }
            set { SetValue(ShowIconsProperty, value); }
        }

        /// <summary>Dibuja el menú con el aspecto del moderno.</summary>
        public bool IsModern
        {
            get { return (bool)GetValue(IsModernProperty); }
            set { SetValue(IsModernProperty, value); }
        }

        private void MenuList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            EntryActivated?.Invoke(this, EventArgs.Empty);
        }

        private void MenuList_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers == ModifierKeys.None) KeyRequested?.Invoke(this, e);
        }

        private void MenuList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Al volver a llenar la lista se pierde la selección, pero no la ha cambiado nadie.
            if (!isSelecting && MenuList.SelectedItem is MenuEntry entry) EntryChosen?.Invoke(this, entry);
        }

        private void MenuList_MouseMove(object sender, MouseEventArgs e)
        {
            var item = ItemsControl.ContainerFromElement(MenuList, e.OriginalSource as DependencyObject) as ListBoxItem;
            if (item?.DataContext is not MenuEntry entry || ReferenceEquals(hoveredEntry, entry)) return;
            hoveredEntry = entry;
            EntryHovered?.Invoke(this, entry);
        }

        private void MenuList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            dragStartPoint = e.GetPosition(MenuList);
            ListBoxItem? item = ItemsControl.ContainerFromElement(MenuList, e.OriginalSource as DependencyObject) as ListBoxItem;
            dragCandidate = item?.DataContext as MenuEntry;
            if (dragCandidate != null && CanDrag?.Invoke(dragCandidate) != true)
            {
                dragCandidate = null;
            }
        }

        private void MenuList_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            MenuEntry? candidate = dragCandidate;
            if (e.LeftButton != MouseButtonState.Pressed || candidate == null)
            {
                return;
            }

            Point position = e.GetPosition(MenuList);
            if (Math.Abs(position.X - dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(position.Y - dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            var data = new DataObject(typeof(MenuEntry), candidate);
            dragCandidate = null;
            DragDrop.DoDragDrop(MenuList, data, DragDropEffects.Move);
            DragEnded?.Invoke(this, EventArgs.Empty);
        }

        private void MenuList_DragOver(object sender, DragEventArgs e)
        {
            MenuEntryDrop? drop = e.Data.GetData(typeof(MenuEntry)) is MenuEntry source ? DragOver(source, e.GetPosition(MenuList)) : null;
            e.Effects = drop == null ? DragDropEffects.None : DragDropEffects.Move;
            e.Handled = true;
        }

        private void MenuList_DragLeave(object sender, DragEventArgs e)
        {
            // También llega al pasar de una fila a otra.
            if (!new Rect(MenuList.RenderSize).Contains(e.GetPosition(MenuList))) ShowDrop(null);
        }

        private void MenuList_Drop(object sender, DragEventArgs e)
        {
            MenuEntryDrop? drop = e.Data.GetData(typeof(MenuEntry)) is MenuEntry source ? DragOver(source, e.GetPosition(MenuList)) : null;
            ShowDrop(null);
            if (drop != null) Dropped?.Invoke(this, drop);
            e.Handled = true;
        }

        /// <summary>Marca dónde caería la entrada. Al detenerse sobre un submenú, se abre como al pasar el ratón.</summary>
        internal MenuEntryDrop? DragOver(MenuEntry source, Point position)
        {
            ListBoxItem? row = GetRow(position);
            if (row?.DataContext is MenuEntry entry && !ReferenceEquals(hoveredEntry, entry))
            {
                hoveredEntry = entry;
                EntryHovered?.Invoke(this, entry);
            }
            MenuEntryDrop? drop = FindDrop(source, row, position);
            ShowDrop(drop);
            return drop;
        }

        /// <summary>
        /// En el centro de una fila se suelta dentro, y cerca de los bordes, encima o debajo. Si en la fila no se puede, vale el
        /// menú entero.
        /// </summary>
        private MenuEntryDrop? FindDrop(MenuEntry source, ListBoxItem? row, Point position)
        {
            if (CanDrop == null) return null;
            if (row?.DataContext is MenuEntry target)
            {
                if (ReferenceEquals(source, target)) return null;
                double offset = MenuList.TranslatePoint(position, row).Y / row.ActualHeight;
                DropPosition edge = offset < 0.5 ? DropPosition.Above : DropPosition.Below;
                foreach (DropPosition place in offset is > 0.25 and < 0.75 ? new[] { DropPosition.Inside, edge } : new[] { edge, DropPosition.Inside })
                {
                    var drop = new MenuEntryDrop(source, target, Menu, place);
                    if (CanDrop(drop)) return drop;
                }
            }

            var whole = new MenuEntryDrop(source, null, Menu, DropPosition.Inside);
            return CanDrop(whole) ? whole : null;
        }

        /// <summary>Busca por posición, porque los comandos de Windows no responden al ratón.</summary>
        private ListBoxItem? GetRow(Point position) => Enumerable.Range(0, MenuList.Items.Count)
            .Select(index => MenuList.ItemContainerGenerator.ContainerFromIndex(index) as ListBoxItem)
            .FirstOrDefault(row => row is { IsVisible: true, ActualHeight: > 0 } && MenuList.TranslatePoint(position, row).Y is double top && top >= 0 && top < row.ActualHeight);

        internal void ShowDrop(MenuEntryDrop? drop)
        {
            if (Equals(currentDrop, drop)) return;
            if (currentDrop?.Target is { } previous) previous.DropPosition = null;
            currentDrop = drop;
            if (drop?.Target is { } target) target.DropPosition = drop.Position;
            DropArea.Visibility = drop != null && drop.Target == null ? Visibility.Visible : Visibility.Collapsed;
            DropChanged?.Invoke(this, drop);
        }

        private void MenuList_Unloaded(object sender, RoutedEventArgs e) => ShowDrop(null);
    }
}

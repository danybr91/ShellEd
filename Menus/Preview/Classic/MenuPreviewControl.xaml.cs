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
        private MenuEntry? dropIndicatorEntry;
        private MenuEntry? hoveredEntry;
        private bool isSelecting;

        public MenuPreviewControl()
        {
            InitializeComponent();
            ((INotifyCollectionChanged)MenuList.Items).CollectionChanged += (sender, e) => ItemsChanged?.Invoke(this, EventArgs.Empty);
            MouseLeave += (sender, e) => hoveredEntry = null;
        }
        public event EventHandler? EntryActivated;
        public event EventHandler<MenuEntryMoveRequestedEventArgs>? MoveRequested;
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
            ClearDropIndicator();
            dragStartPoint = e.GetPosition(MenuList);
            ListBoxItem? item = ItemsControl.ContainerFromElement(MenuList, e.OriginalSource as DependencyObject) as ListBoxItem;
            dragCandidate = item?.DataContext as MenuEntry;
            if (!CanMove(dragCandidate))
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
            DragDrop.DoDragDrop(MenuList, data, DragDropEffects.Move);
            dragCandidate = null;
        }

        private void MenuList_DragOver(object sender, DragEventArgs e)
        {
            MenuEntry? source = e.Data.GetData(typeof(MenuEntry)) as MenuEntry;
            ListBoxItem? item = ItemsControl.ContainerFromElement(MenuList, e.OriginalSource as DependencyObject) as ListBoxItem;
            MenuEntry? target = item?.DataContext as MenuEntry;
            if (item != null && source != null && target != null
                && CanMove(source) && CanMove(target) && !ReferenceEquals(source, target))
            {
                bool below = e.GetPosition(item).Y >= item.ActualHeight / 2;
                SetDropIndicator(target, below);
                e.Effects = DragDropEffects.Move;
            }
            else
            {
                ClearDropIndicator();
                e.Effects = DragDropEffects.None;
            }

            e.Handled = true;
        }

        private void MenuList_Drop(object sender, DragEventArgs e)
        {
            MenuEntry? source = e.Data.GetData(typeof(MenuEntry)) as MenuEntry;
            ListBoxItem? item = ItemsControl.ContainerFromElement(MenuList, e.OriginalSource as DependencyObject) as ListBoxItem;
            MenuEntry? target = item?.DataContext as MenuEntry;
            if (item == null || source == null || target == null || !CanMove(source) || !CanMove(target)
                || ReferenceEquals(source, target))
            {
                ClearDropIndicator();
                return;
            }

            bool below = e.GetPosition(item).Y >= item.ActualHeight / 2;
            MoveRequested?.Invoke(this, new MenuEntryMoveRequestedEventArgs(source, target, below));
            ClearDropIndicator();
            e.Handled = true;
        }

        private void MenuList_Unloaded(object sender, RoutedEventArgs e)
        {
            ClearDropIndicator();
        }

        private void SetDropIndicator(MenuEntry entry, bool below)
        {
            if (!ReferenceEquals(dropIndicatorEntry, entry) && dropIndicatorEntry != null)
            {
                dropIndicatorEntry.IsDropTarget = false;
            }

            dropIndicatorEntry = entry;
            if (dropIndicatorEntry != null)
            {
                dropIndicatorEntry.DropIndicatorIsBelow = below;
                dropIndicatorEntry.IsDropTarget = true;
            }
        }

        private void ClearDropIndicator()
        {
            if (dropIndicatorEntry != null)
            {
                dropIndicatorEntry.IsDropTarget = false;
                dropIndicatorEntry.DropIndicatorIsBelow = false;
                dropIndicatorEntry = null;
            }
        }

        private static bool CanMove(IMenuEntry? entry)
        {
            return entry?.CanReorder == true;
        }
    }
}

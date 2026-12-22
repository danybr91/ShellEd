using System;
using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace ShellEd
{
    /// <summary>Muestra el menú contextual y gestiona sus interacciones visuales.</summary>
    public partial class MenuPreviewControl : UserControl
    {
        public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
            nameof(ItemsSource), typeof(IEnumerable), typeof(MenuPreviewControl), new PropertyMetadata(null));

        public static readonly DependencyProperty SelectedItemProperty = DependencyProperty.Register(
            nameof(SelectedItem), typeof(MenuEntry), typeof(MenuPreviewControl),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

        public static readonly DependencyProperty ShowIconsProperty = DependencyProperty.Register(
            nameof(ShowIcons), typeof(bool), typeof(MenuPreviewControl), new PropertyMetadata(false));

        public static readonly DependencyProperty IsSubmenuProperty = DependencyProperty.Register(
            nameof(IsSubmenu), typeof(bool), typeof(MenuPreviewControl), new PropertyMetadata(false));

        private Point dragStartPoint;
        private MenuEntry? dragCandidate;
        private MenuEntry? dropIndicatorEntry;

        public MenuPreviewControl()
        {
            InitializeComponent();
        }

        public event EventHandler? EntryActivated;
        public event EventHandler<MenuEntryMoveRequestedEventArgs>? MoveRequested;

        public IEnumerable? ItemsSource
        {
            get { return (IEnumerable?)GetValue(ItemsSourceProperty); }
            set { SetValue(ItemsSourceProperty, value); }
        }

        public MenuEntry? SelectedItem
        {
            get { return (MenuEntry?)GetValue(SelectedItemProperty); }
            set { SetValue(SelectedItemProperty, value); }
        }

        public bool ShowIcons
        {
            get { return (bool)GetValue(ShowIconsProperty); }
            set { SetValue(ShowIconsProperty, value); }
        }

        /// <summary>Indica si se muestra el contenido de un submenú, donde no se pueden mover otros submenús.</summary>
        public bool IsSubmenu
        {
            get { return (bool)GetValue(IsSubmenuProperty); }
            set { SetValue(IsSubmenuProperty, value); }
        }

        private void MenuList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            EntryActivated?.Invoke(this, EventArgs.Empty);
        }

        private void MenuList_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || SelectedItem == null)
            {
                return;
            }

            EntryActivated?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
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

        private bool CanMove(IMenuEntry? entry)
        {
            return SubmenuRules.CanReorder(entry, IsSubmenu);
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace ShellEd
{
    public partial class ModernMenuPreviewControl : UserControl
    {
        public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
            nameof(ItemsSource), typeof(IEnumerable<ModernMenuEntry>), typeof(ModernMenuPreviewControl),
            new PropertyMetadata(null, ItemsSourceChanged));

        public static readonly DependencyProperty ShowItemActionsProperty = DependencyProperty.Register(
            nameof(ShowItemActions), typeof(bool), typeof(ModernMenuPreviewControl), new PropertyMetadata(true));

        public ModernMenuPreviewControl()
        {
            InitializeComponent();
        }

        public IEnumerable<ModernMenuEntry> ItemsSource
        {
            get => (IEnumerable<ModernMenuEntry>)GetValue(ItemsSourceProperty);
            set => SetValue(ItemsSourceProperty, value);
        }

        public bool ShowItemActions
        {
            get => (bool)GetValue(ShowItemActionsProperty);
            set => SetValue(ShowItemActionsProperty, value);
        }

        private static void ItemsSourceChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        {
            var control = (ModernMenuPreviewControl)sender;
            control.PreviewGroups.ItemsSource = (e.NewValue as IEnumerable<ModernMenuEntry> ?? Enumerable.Empty<ModernMenuEntry>())
                .DistinctBy(entry => (entry.Package, entry.ClassId, entry.Name))
                .GroupBy(entry => entry.Package)
                .Select(group => new
                {
                    Package = group.Key,
                    Commands = group.Select(entry => FormatIdentifier(entry.Name)).ToList()
                }).ToList();
        }

        internal static string FormatIdentifier(string identifier)
        {
            string words = Regex.Replace(identifier, @"([A-Z]+)([A-Z][a-z])", "$1 $2");
            return Regex.Replace(words, @"([a-z0-9])([A-Z])", "$1 $2");
        }
    }
}

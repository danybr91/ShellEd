using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ShellEd
{
    /// <summary>Elige a qué menú se copia una entrada y explica antes qué no se puede llevar.</summary>
    public partial class CopyEntryDialog : Window
    {
        private readonly MenuEntry source;
        private readonly IReadOnlyList<CopyDestination> destinations;
        private readonly Func<CopyDestination, IEnumerable<MenuEntry>> getMenus;
        private readonly Func<CopyDestination, string> getBlock;

        /// <param name="current">Menú en el que está la entrada. Es el tipo que se propone.</param>
        /// <param name="getMenus">Submenús de un destino en los que se puede copiar.</param>
        /// <param name="getBlock">Motivo por el que un destino no admite más entradas, o null.</param>
        internal CopyEntryDialog(MenuEntry source, CopyDestination current, IReadOnlyList<CopyDestination> destinations,
            Func<CopyDestination, IEnumerable<MenuEntry>> getMenus, Func<CopyDestination, string> getBlock)
        {
            this.source = source;
            this.destinations = destinations;
            this.getMenus = getMenus;
            this.getBlock = getBlock;
            InitializeComponent();
            Heading.Text = "Copiar «" + source.Name + "»" + (source.IsMenu ? " con su contenido" : null);
            Menus.IsEnabled = !source.IsMenu;
            Menus.ToolTip = source.IsMenu ? MenuEntryCopy.OneLevelMessage : null;
            ToolTipService.SetShowOnDisabled(Menus, true);
            KindLabel.Visibility = KindPanel.Visibility = destinations.Any(item => item.IsModern) ? Visibility.Visible : Visibility.Collapsed;
            (current.IsModern ? ModernRadio : ClassicRadio).IsChecked = true;
            Places.SelectedItem = Places.Items.Cast<CopyDestination>().FirstOrDefault(item => !item.IsSameMenu(current));
        }

        internal CopyDestination Destination { get; private set; }

        private void Kind_Checked(object sender, RoutedEventArgs e)
        {
            string previous = (Places.SelectedItem as CopyDestination)?.Name;
            var places = destinations.Where(item => item.IsModern == (ModernRadio.IsChecked == true)).ToList();
            Places.ItemsSource = places;
            Places.SelectedItem = places.FirstOrDefault(item => item.Name == previous) ?? places.FirstOrDefault();
        }

        private void Places_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (Places.SelectedItem is not CopyDestination place) return;
            var menus = new List<KeyValuePair<string, MenuEntry>> { new("Primer nivel del menú", null) };
            if (!source.IsMenu) menus.AddRange(getMenus(place).Select(menu => new KeyValuePair<string, MenuEntry>("Submenú «" + menu.Name + "»", menu)));
            Menus.ItemsSource = menus;
            Menus.SelectedIndex = 0;
            UpdateDestination();
        }

        private void Menus_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateDestination();

        private void UpdateDestination()
        {
            if (Menus.SelectedItem is not KeyValuePair<string, MenuEntry> menu || Places.SelectedItem is not CopyDestination place) return;
            Destination = place with { Menu = menu.Value };
            MenuEntryCopy copy = MenuEntryCopy.Create(source, Destination);
            string error = getBlock(Destination) ?? copy.Error;
            CopyButton.IsEnabled = error == null;
            Message.Text = error != null ? "No se puede copiar: " + char.ToLower(error[0]) + error.Substring(1) : Describe(copy);
            MessagePanel.Visibility = Message.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private static string Describe(MenuEntryCopy copy)
        {
            var lines = new List<string>();
            if (copy.Excluded.Count > 0)
            {
                lines.Add("Se quedan fuera de la copia:");
                lines.AddRange(copy.Excluded.Select(text => "• " + text));
                if (copy.Notes.Count > 0) lines.Add("Además:");
            }
            lines.AddRange(copy.Notes.Select(text => (copy.Notes.Count + copy.Excluded.Count > 1 ? "• " : null) + text));
            return string.Join("\n", lines);
        }

        private void Copy_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    }
}

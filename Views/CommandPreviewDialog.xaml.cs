using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace ShellEd
{
    /// <summary>Muestra ejemplos coloreados de la línea del Registro sin ejecutar el comando.</summary>
    public partial class CommandPreviewDialog : Window
    {
        public CommandPreviewDialog(MenuEntry entry)
        {
            InitializeComponent();
            AddExamples(CommandPreviewService.BuildExamples(entry));
        }

        private void AddExamples(System.Collections.Generic.IList<CommandPreviewExample> examples)
        {
            foreach (CommandPreviewExample example in examples)
            {
                Border card = new Border
                {
                    Background = Brushes.White,
                    BorderBrush = new SolidColorBrush(Color.FromRgb(224, 227, 232)),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(12),
                    Margin = new Thickness(0, 0, 0, 10)
                };
                StackPanel content = new StackPanel();
                content.Children.Add(new TextBlock
                {
                    Text = example.Title,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromRgb(52, 58, 64)),
                    Margin = new Thickness(0, 0, 0, 7)
                });

                foreach (CommandPreviewLine line in example.Lines)
                {
                    TextBlock command = CreateCommandText(line);
                    Border commandBorder = new Border
                    {
                        Background = new SolidColorBrush(Color.FromRgb(248, 249, 250)),
                        Padding = new Thickness(8),
                        Margin = new Thickness(0, 0, 0, 5),
                        Child = command
                    };
                    content.Children.Add(commandBorder);
                }

                card.Child = content;
                ExamplesPanel.Children.Add(card);
            }
        }

        private static TextBlock CreateCommandText(CommandPreviewLine line)
        {
            TextBlock text = new TextBlock
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                ToolTip = line.Text
            };
            for (int index = 0; index < line.Segments.Count; index++)
            {
                CommandPreviewSegment segment = line.Segments[index];
                text.Inlines.Add(new Run(segment.Text)
                {
                    Foreground = new SolidColorBrush(Color.FromRgb(52, 58, 64)),
                    Background = CommandSyntaxTextBox.GetSegmentBackground(line, index)
                });
            }

            return text;
        }
    }
}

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
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(12),
                    Margin = new Thickness(0, 0, 0, 10)
                };
                card.SetResourceReference(Border.BackgroundProperty, "Surface");
                card.SetResourceReference(Border.BorderBrushProperty, "Line");
                StackPanel content = new StackPanel();
                content.Children.Add(new TextBlock
                {
                    Text = example.Title,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 0, 0, 7)
                });

                foreach (CommandPreviewLine line in example.Lines)
                {
                    TextBlock command = CreateCommandText(line);
                    Border commandBorder = new Border
                    {
                        Padding = new Thickness(8),
                        Margin = new Thickness(0, 0, 0, 5),
                        Child = command
                    };
                    commandBorder.SetResourceReference(Border.BackgroundProperty, "CodeSurface");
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
                var run = new Run(segment.Text);
                if (CommandSyntaxTextBox.GetSegmentColor(line, index) is { } color) run.SetResourceReference(TextElement.BackgroundProperty, color);
                text.Inlines.Add(run);
            }

            return text;
        }
    }
}

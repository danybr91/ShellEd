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
            string warning = CommandValidationService.GetWarning(entry);
            if (!string.IsNullOrEmpty(warning))
            {
                WarningText.Text = warning + " El aviso no bloquea el guardado.";
                WarningPanel.Visibility = Visibility.Visible;
            }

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
                    if (line.HasUnclosedQuote)
                    {
                        content.Children.Add(new TextBlock
                        {
                            Text = "Hay una comilla doble sin pareja en estos parámetros.",
                            Foreground = new SolidColorBrush(Color.FromRgb(198, 40, 40)),
                            FontSize = 11,
                            Margin = new Thickness(0, 0, 0, 5)
                        });
                    }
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
            foreach (CommandPreviewSegment segment in line.Segments)
            {
                text.Inlines.Add(new Run(segment.Text)
                {
                    Foreground = GetSegmentBrush(segment.Kind)
                });
            }

            return text;
        }

        private static Brush GetSegmentBrush(CommandPreviewSegmentKind kind)
        {
            switch (kind)
            {
                case CommandPreviewSegmentKind.Executable:
                    return new SolidColorBrush(Color.FromRgb(31, 79, 130));
                case CommandPreviewSegmentKind.QuotedParameter:
                    return new SolidColorBrush(Color.FromRgb(23, 128, 91));
                case CommandPreviewSegmentKind.UnquotedWildcard:
                    return new SolidColorBrush(Color.FromRgb(180, 35, 24));
                case CommandPreviewSegmentKind.Quote:
                    return new SolidColorBrush(Color.FromRgb(166, 94, 0));
                case CommandPreviewSegmentKind.UnclosedQuote:
                    return new SolidColorBrush(Color.FromRgb(198, 40, 40));
                default:
                    return new SolidColorBrush(Color.FromRgb(52, 58, 64));
            }
        }
    }
}

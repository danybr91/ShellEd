using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace ShellEd
{
    /// <summary>Edita un campo del comando y resalta sus partes según los valores visibles.</summary>
    public sealed class CommandSyntaxTextBox : RichTextBox
    {
        private bool isUpdatingDocument;
        private bool isApplyingSyntax;

        public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
            nameof(Text), typeof(string), typeof(CommandSyntaxTextBox),
            new FrameworkPropertyMetadata(String.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                TextChangedCallback));

        public static readonly DependencyProperty ExecutableTextProperty = DependencyProperty.Register(
            nameof(ExecutableText), typeof(string), typeof(CommandSyntaxTextBox),
            new FrameworkPropertyMetadata(String.Empty, ContextChangedCallback));

        public static readonly DependencyProperty ParametersTextProperty = DependencyProperty.Register(
            nameof(ParametersText), typeof(string), typeof(CommandSyntaxTextBox),
            new FrameworkPropertyMetadata(String.Empty, ContextChangedCallback));

        public static readonly DependencyProperty FieldProperty = DependencyProperty.Register(
            nameof(Field), typeof(CommandSyntaxField), typeof(CommandSyntaxTextBox),
            new FrameworkPropertyMetadata(CommandSyntaxField.Executable, ContextChangedCallback));

        public CommandSyntaxTextBox()
        {
            Document = new FlowDocument(new Paragraph());
            Document.PagePadding = new Thickness(0);
            LostKeyboardFocus += (sender, args) => ApplySyntaxHighlighting();
            // Los colores se escriben en el texto y hay que renovarlos si cambia el tema.
            Loaded += (sender, args) =>
            {
                AppTheme.Changed -= ApplySyntaxHighlighting;
                AppTheme.Changed += ApplySyntaxHighlighting;
                ApplySyntaxHighlighting();
            };
            Unloaded += (sender, args) => AppTheme.Changed -= ApplySyntaxHighlighting;
        }

        /// <summary>Texto editable del campo, enlazable en ambos sentidos.</summary>
        public string Text
        {
            get { return (string)GetValue(TextProperty); }
            set { SetValue(TextProperty, value); }
        }

        /// <summary>Ruta del ejecutable usada para clasificar ambos campos.</summary>
        public string ExecutableText
        {
            get { return (string)GetValue(ExecutableTextProperty); }
            set { SetValue(ExecutableTextProperty, value); }
        }

        /// <summary>Parámetros usados para clasificar ambos campos.</summary>
        public string ParametersText
        {
            get { return (string)GetValue(ParametersTextProperty); }
            set { SetValue(ParametersTextProperty, value); }
        }

        /// <summary>Indica qué parte de la línea muestra este control.</summary>
        public CommandSyntaxField Field
        {
            get { return (CommandSyntaxField)GetValue(FieldProperty); }
            set { SetValue(FieldProperty, value); }
        }

        /// <summary>Nombre del color de fondo de una parte, o null si no lleva.</summary>
        internal static string GetSegmentColor(CommandPreviewSegmentKind kind)
        {
            switch (kind)
            {
                case CommandPreviewSegmentKind.Executable:
                    return "SyntaxExecutable";
                case CommandPreviewSegmentKind.QuotedParameter:
                    return "SyntaxQuoted";
                case CommandPreviewSegmentKind.UnclosedQuote:
                    return "SyntaxUnclosed";
                case CommandPreviewSegmentKind.ParameterDelimiter:
                    return null;
                default:
                    return "SyntaxParameter";
            }
        }

        internal static string GetSegmentColor(CommandPreviewLine line, int index)
        {
            CommandPreviewSegment segment = line.Segments[index];
            if (segment.Kind == CommandPreviewSegmentKind.Quote)
            {
                if (index + 1 < line.Segments.Count)
                {
                    CommandPreviewSegmentKind nextKind = line.Segments[index + 1].Kind;
                    if (nextKind == CommandPreviewSegmentKind.Executable
                        || nextKind == CommandPreviewSegmentKind.QuotedParameter)
                    {
                        return GetSegmentColor(nextKind);
                    }
                }

                if (index > 0)
                {
                    return GetSegmentColor(line.Segments[index - 1].Kind);
                }
            }

            return GetSegmentColor(segment.Kind);
        }

        protected override void OnTextChanged(TextChangedEventArgs e)
        {
            if (isApplyingSyntax)
            {
                return;
            }

            if (!isUpdatingDocument)
            {
                SetCurrentValue(TextProperty, GetEditorText());
            }

            base.OnTextChanged(e);
        }

        private static void TextChangedCallback(DependencyObject dependencyObject,
            DependencyPropertyChangedEventArgs e)
        {
            CommandSyntaxTextBox editor = (CommandSyntaxTextBox)dependencyObject;
            string text = (string)e.NewValue ?? String.Empty;
            if (!String.Equals(editor.GetEditorText(), text, StringComparison.Ordinal))
            {
                editor.SetEditorText(text);
            }
            else
            {
                editor.ApplySyntaxHighlighting();
            }
        }

        private static void ContextChangedCallback(DependencyObject dependencyObject,
            DependencyPropertyChangedEventArgs e)
        {
            CommandSyntaxTextBox editor = (CommandSyntaxTextBox)dependencyObject;
            if (!editor.IsKeyboardFocusWithin)
            {
                editor.ApplySyntaxHighlighting();
            }
        }

        private void SetEditorText(string text)
        {
            isUpdatingDocument = true;
            new TextRange(Document.ContentStart, Document.ContentEnd).Text = text;
            isUpdatingDocument = false;
            ApplySyntaxHighlighting();
        }

        private string GetEditorText()
        {
            string text = new TextRange(Document.ContentStart, Document.ContentEnd).Text;
            if (text.EndsWith("\r\n", StringComparison.Ordinal))
            {
                return text.Substring(0, text.Length - 2);
            }

            if (text.EndsWith("\n", StringComparison.Ordinal))
            {
                return text.Substring(0, text.Length - 1);
            }

            return text;
        }

        private void ApplySyntaxHighlighting()
        {
            if (Document == null)
            {
                return;
            }

            string fieldText = GetEditorText();
            int selectionStart = GetTextOffset(Selection.Start);
            int selectionEnd = GetTextOffset(Selection.End);
            isApplyingSyntax = true;
            try
            {
                TextRange allText = new TextRange(Document.ContentStart, Document.ContentEnd);
                allText.ApplyPropertyValue(TextElement.BackgroundProperty, Brushes.Transparent);
                allText.ApplyPropertyValue(TextElement.ForegroundProperty, AppTheme.GetBrush("Ink"));

                string executable = Field == CommandSyntaxField.Executable ? Text ?? String.Empty : ExecutableText ?? String.Empty;
                string parameters = Field == CommandSyntaxField.Parameters ? Text ?? String.Empty : ParametersText ?? String.Empty;
                string commandLine = CommandPreviewService.BuildEnteredCommandLine(new RegistryMenuEntry
                {
                    Executable = executable,
                    Parameters = parameters
                });
                CommandPreviewLine line = new CommandPreviewLine(commandLine);
                int fieldStart = GetFieldStart(executable, parameters);
                int fieldEnd = fieldStart + fieldText.Length;
                int segmentStart = 0;

                for (int index = 0; index < line.Segments.Count; index++)
                {
                    CommandPreviewSegment segment = line.Segments[index];
                    int segmentEnd = segmentStart + segment.Text.Length;
                    int highlightStart = Math.Max(segmentStart, fieldStart);
                    int highlightEnd = Math.Min(segmentEnd, fieldEnd);
                    if (highlightStart < highlightEnd)
                    {
                        ApplyBackground(highlightStart - fieldStart, highlightEnd - fieldStart,
                            GetSegmentColor(line, index) is { } color ? AppTheme.GetBrush(color) : Brushes.Transparent);
                    }

                    segmentStart = segmentEnd;
                }

                TextPointer start = GetPositionAtTextOffset(Math.Min(selectionStart, fieldText.Length));
                TextPointer end = GetPositionAtTextOffset(Math.Min(selectionEnd, fieldText.Length));
                if (start != null && end != null)
                {
                    Selection.Select(start, end);
                }
            }
            finally
            {
                isApplyingSyntax = false;
            }
        }

        private int GetFieldStart(string executable, string parameters)
        {
            if (Field == CommandSyntaxField.Executable || executable.Length == 0)
            {
                return 0;
            }

            if (parameters.Length == 0)
            {
                return executable.Length;
            }

            return executable.Length + 1;
        }

        private void ApplyBackground(int startOffset, int endOffset, Brush background)
        {
            TextPointer start = GetPositionAtTextOffset(startOffset);
            TextPointer end = GetPositionAtTextOffset(endOffset);
            if (start != null && end != null && start.CompareTo(end) < 0)
            {
                new TextRange(start, end).ApplyPropertyValue(TextElement.BackgroundProperty, background);
            }
        }

        private TextPointer GetPositionAtTextOffset(int textOffset)
        {
            TextPointer pointer = Document.ContentStart;
            int currentOffset = 0;
            while (pointer != null)
            {
                if (pointer.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text)
                {
                    int runLength = pointer.GetTextRunLength(LogicalDirection.Forward);
                    if (textOffset <= currentOffset + runLength)
                    {
                        return pointer.GetPositionAtOffset(textOffset - currentOffset,
                            LogicalDirection.Forward);
                    }

                    currentOffset += runLength;
                }

                pointer = pointer.GetNextContextPosition(LogicalDirection.Forward);
            }

            return Document.ContentEnd;
        }

        private int GetTextOffset(TextPointer position)
        {
            if (position == null)
            {
                return 0;
            }

            string text = new TextRange(Document.ContentStart, position).Text;
            if (text.EndsWith("\r\n", StringComparison.Ordinal))
            {
                return text.Length - 2;
            }

            if (text.EndsWith("\n", StringComparison.Ordinal))
            {
                return text.Length - 1;
            }

            return text.Length;
        }
    }

    /// <summary>Identifica el campo mostrado por un editor de sintaxis.</summary>
    public enum CommandSyntaxField
    {
        Executable,
        Parameters
    }
}

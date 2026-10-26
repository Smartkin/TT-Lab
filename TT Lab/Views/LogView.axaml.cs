using System;
using System.Linq;
using System.Reactive.Disposables.Fluent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using AvaloniaEdit;
using AvaloniaEdit.Rendering;
using AvaloniaEdit.TextMate;
using Dock.Model.Core;
using ReactiveUI;
using ReactiveUI.Avalonia;
using TextMateSharp.Grammars;
using TT_Lab.ViewModels;

namespace TT_Lab.Views;

internal partial class LogView : ReactiveUserControl<LogViewModel>
{
    public LogView()
    {
        InitializeComponent();

        this.WhenActivated(disposables =>
        {
            this.Bind(ViewModel, viewModel => viewModel.Text, view => view.LogText.Document).DisposeWith(disposables);
            this.Bind(ViewModel, viewModel => viewModel.CaretOffset, view => view.LogText.CaretOffset).DisposeWith(disposables);
        });
    }

    private void LogText_OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        var logBox = (TextEditor)sender!;
        LogPanel.Attach(ViewModel!);

        var registryOptions = new RegistryOptions(ThemeName.DarkPlus);
        var textMateInstallation = logBox.InstallTextMate(registryOptions);
        logBox.Options = new TextEditorOptions
        {
            AllowScrollBelowDocument = false,
            EnableHyperlinks = true,
        };
        textMateInstallation.SetGrammar(registryOptions.GetScopeByExtension(".log"));
        // Located lines (a compile error) are links to their file at their line
        var generators = logBox.TextArea.TextView.ElementGenerators;
        if (!generators.OfType<SourceLinkGenerator>().Any())
        {
            generators.Add(new SourceLinkGenerator(() => ViewModel?.Links));
        }

        logBox.TextChanged += LogBoxOnTextChanged;
    }

    private void LogBoxOnTextChanged(object? sender, EventArgs e)
    {
        var logBox = (TextEditor)sender!;
        logBox.ScrollToEnd();
    }

    // The located lines' text drawn as links: underlined, a hand over them, a click (no Ctrl needed) opening their file at their line
    private sealed class SourceLinkGenerator(Func<AvaloniaEdit.Document.TextSegmentCollection<SourceLinkSegment>?> links) : VisualLineElementGenerator
    {
        public override int GetFirstInterestedOffset(int startOffset)
        {
            var end = CurrentContext.VisualLine.LastDocumentLine.EndOffset;
            var link = links()?.FindFirstSegmentWithStartAfter(startOffset);
            return link != null && link.StartOffset < end ? link.StartOffset : -1;
        }

        public override VisualLineElement? ConstructElement(int offset)
        {
            var link = links()?.FindSegmentsContaining(offset).FirstOrDefault(segment => segment.StartOffset == offset);
            if (link == null || link.Length == 0)
            {
                return null;
            }

            var end = Math.Min(link.EndOffset, CurrentContext.VisualLine.LastDocumentLine.EndOffset);
            return new SourceLinkElement(CurrentContext.VisualLine, end - offset, link.Location);
        }
    }

    private sealed class SourceLinkElement(VisualLine line, int length, Log.SourceLocation location) : VisualLineText(line, length)
    {
        public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context)
        {
            TextRunProperties.SetForegroundBrush(context.TextView.LinkTextForegroundBrush);
            TextRunProperties.SetTextDecorations(TextDecorations.Underline);
            return base.CreateTextRun(startVisualColumn, context);
        }

        protected override VisualLineText CreateInstance(int length) => new SourceLinkElement(ParentVisualLine, length, location);

        protected override void OnQueryCursor(PointerEventArgs e)
        {
            if (e.Source is InputElement element)
            {
                element.Cursor = new Cursor(StandardCursorType.Hand);
                e.Handled = true;
            }
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(e.Source as Visual).Properties.IsLeftButtonPressed)
            {
                return;
            }

            LogViewModel.OpenLocation(location);
            e.Handled = true;
        }
    }
}

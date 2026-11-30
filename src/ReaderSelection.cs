using System;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace FloatLeaf
{
    internal sealed partial class ReaderContent
    {
        internal event Func<string, int, int, string> ExcerptRequested;
        internal event Action TextCopied;
        internal event Action<Point> PageClicked;

        private readonly Border selectionBar = new Border();
        private readonly Button excerptButton = SelectionButton("SaveExcerpt");
        private readonly Button copyButton = SelectionButton("CopySelection");
        private Point selectionPoint;
        private Point? pressPoint;
        private bool dragged, selectingWords;

        internal bool SelectionInProgress
        {
            get { return pressPoint.HasValue && Mouse.LeftButton == MouseButtonState.Pressed; }
        }

        private TextSelection ActiveSelection
        {
            get { return Paged ? pageViewer.Selection : scroll.Selection; }
        }

        private DocumentPageView CreatePageView()
        {
            // The viewer's native text editor needs an adorner layer around the page.
            // Keep the same single-page layout and the reader's own navigation.
            var view = new FrameworkElementFactory(typeof(DocumentPageView), "ReadingPageView");
            view.SetValue(DocumentPageView.StretchProperty, Stretch.None);
            var layer = new FrameworkElementFactory(typeof(AdornerDecorator));
            layer.AppendChild(view);
            pageViewer.Template = new ControlTemplate(typeof(FlowDocumentPageViewer)) { VisualTree = layer };
            pageViewer.FocusVisualStyle = null;
            pageViewer.MinZoom = pageViewer.MaxZoom = 100;
            pageViewer.IsInactiveSelectionHighlightEnabled = true;
            pageViewer.ApplyTemplate();
            return (DocumentPageView)pageViewer.Template.FindName("ReadingPageView", pageViewer);
        }

        private static Button SelectionButton(string id)
        {
            var button = new Button {
                Padding = new Thickness(10, 4, 10, 4),
                FontFamily = ReaderStyle.Interface, FontSize = 13, Cursor = Cursors.Hand, Focusable = false
            };
            button.SetResourceReference(Control.ForegroundProperty, "PanelInk");
            var frame = new FrameworkElementFactory(typeof(Border));
            frame.Name = "Surface";
            frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
            frame.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            frame.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            frame.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            var template = new ControlTemplate(typeof(Button)) { VisualTree = frame };
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("PanelHover"), "Surface"));
            template.Triggers.Add(hover);
            var pressed = new Trigger { Property = Button.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("PanelPressed"), "Surface"));
            template.Triggers.Add(pressed);
            button.Template = template;
            AutomationProperties.SetAutomationId(button, id);
            return button;
        }

        private void InitializeSelectionBar()
        {
            selectionBar.HorizontalAlignment = HorizontalAlignment.Left;
            selectionBar.VerticalAlignment = VerticalAlignment.Top;
            selectionBar.SetResourceReference(Border.BackgroundProperty, "PanelPaper");
            selectionBar.SetResourceReference(Border.BorderBrushProperty, "PanelEdge");
            selectionBar.BorderThickness = new Thickness(1);
            selectionBar.CornerRadius = new CornerRadius(4);
            selectionBar.Visibility = Visibility.Collapsed;
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Background = ReaderStyle.InputSurface };
            actions.Children.Add(excerptButton);
            var divider = new Border { Width = 1, Height = 13 };
            divider.SetResourceReference(Border.BackgroundProperty, "PanelEdge");
            actions.Children.Add(divider);
            actions.Children.Add(copyButton);
            selectionBar.Child = actions;
            Children.Add(selectionBar);
            excerptButton.Click += delegate {
                TextPointer start;
                string text = SelectedBodyText(out start);
                if (text != null && ExcerptRequested != null) {
                    int paragraph, offset;
                    LocateText(start, out paragraph, out offset);
                    string error = ExcerptRequested(text, paragraph, offset);
                    if (error != null) {
                        OfferRetry(excerptButton, ReaderText.Get("重试摘抄", "Retry save"), error);
                        return;
                    }
                }
                ResetExcerpt();
            };
            copyButton.Click += delegate {
                string text = SelectedBodyText();
                if (text != null) {
                    try { Clipboard.SetText(text, TextDataFormat.UnicodeText); }
                    catch (ExternalException error) { OfferCopyRetry(error); return; }
                    catch (SecurityException error) { OfferCopyRetry(error); return; }
                    if (TextCopied != null) TextCopied();
                }
                ResetExcerpt();
            };

            PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                if (selectionBar.IsMouseOver) return;
                selectionBar.Visibility = Visibility.Collapsed;
                pressPoint = e.GetPosition(this);
                dragged = false;
                selectingWords = e.ClickCount > 1 || Keyboard.Modifiers == ModifierKeys.Shift;
            };
            AddHandler(Mouse.MouseMoveEvent, new MouseEventHandler(delegate(object sender, MouseEventArgs e) {
                if (SelectionInProgress && !dragged) dragged = MovedFromPress(e.GetPosition(this));
            }), true);
            // Read the native selection after the text editor processes button-up.
            AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler(EndSelectionGesture), true);
            PreviewMouseWheel += delegate { selectionBar.Visibility = Visibility.Collapsed; };
            PreviewKeyDown += delegate { selectionBar.Visibility = Visibility.Collapsed; };
            LostKeyboardFocus += delegate {
                if (!IsKeyboardFocusWithin) selectionBar.Visibility = Visibility.Collapsed;
            };
            scroll.IsInactiveSelectionHighlightEnabled = true;
        }

        private bool MovedFromPress(Point point)
        {
            Vector move = point - pressPoint.Value;
            return Math.Abs(move.X) >= SystemParameters.MinimumHorizontalDragDistance ||
                Math.Abs(move.Y) >= SystemParameters.MinimumVerticalDragDistance;
        }

        private void EndSelectionGesture(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left || !pressPoint.HasValue) return;
            Point point = e.GetPosition(this);
            bool wasDrag = dragged || MovedFromPress(point);
            pressPoint = null;
            if (wasDrag || selectingWords) {
                if (SelectedBodyText() != null) ShowSelectionBar(point);
            } else if (Paged && Keyboard.Modifiers == ModifierKeys.None && PageClicked != null) {
                PageClicked(point);
            }
        }

        internal string SelectedBodyText()
        {
            TextPointer start;
            return SelectedBodyText(out start);
        }

        private string SelectedBodyText(out TextPointer start)
        {
            start = null;
            TextSelection selection = ActiveSelection;
            if (currentChapter == null || selection == null || selection.IsEmpty) return null;
            start = selection.Start;
            TextPointer end = selection.End;
            if (start.CompareTo(body.ContentStart) < 0) start = body.ContentStart;
            if (end.CompareTo(body.ContentEnd) > 0) end = body.ContentEnd;
            // A selection can begin between paragraphs or at a formatting boundary.
            while (start != null && start.CompareTo(end) < 0 &&
                start.GetPointerContext(LogicalDirection.Forward) != TextPointerContext.Text)
                start = start.GetNextContextPosition(LogicalDirection.Forward);
            if (start == null || start.CompareTo(end) >= 0) return null;
            string text = new TextRange(start, end).Text.TrimEnd('\r', '\n');
            return String.IsNullOrWhiteSpace(text) ? null : text;
        }

        private void OfferCopyRetry(Exception error)
        {
            OfferRetry(copyButton, ReaderText.Get("重试复制", "Retry copy"), error.Message);
        }

        private void OfferRetry(Button button, string label, string error)
        {
            button.Content = label;
            button.ToolTip = error;
            PlaceSelectionBar();
        }

        private void ShowSelectionBar(Point point)
        {
            selectionPoint = point;
            excerptButton.Content = ReaderText.Get("摘抄", "Save excerpt");
            copyButton.Content = ReaderText.Get("复制", "Copy");
            excerptButton.ToolTip = copyButton.ToolTip = null;
            selectionBar.Visibility = Visibility.Visible;
            PlaceSelectionBar();
        }

        private void PlaceSelectionBar()
        {
            selectionBar.Margin = new Thickness(0);
            selectionBar.Measure(new Size(Double.PositiveInfinity, Double.PositiveInfinity));
            Size size = selectionBar.DesiredSize;
            double x = Math.Max(0, Math.Min(selectionPoint.X, ActualWidth - size.Width));
            double y = selectionPoint.Y + 8;
            if (y + size.Height > ActualHeight) y = selectionPoint.Y - size.Height - 8;
            selectionBar.Margin = new Thickness(x, Math.Max(0, Math.Min(y, ActualHeight - size.Height)), 0, 0);
        }

        private void ResetExcerpt()
        {
            pressPoint = null;
            selectionBar.Visibility = Visibility.Collapsed;
            var selection = ActiveSelection;
            if (selection != null && !selection.IsEmpty) selection.Select(selection.Start, selection.Start);
        }
    }
}

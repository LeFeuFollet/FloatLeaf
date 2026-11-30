using System;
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
        internal event Func<string, string> ExcerptRequested;
        internal event Action<Point> PageClicked;

        private readonly Button excerptButton = new Button();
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

        private void InitializeExcerptButton()
        {
            excerptButton.HorizontalAlignment = HorizontalAlignment.Left;
            excerptButton.VerticalAlignment = VerticalAlignment.Top;
            excerptButton.Background = ReaderStyle.Brush("#303135", 1);
            excerptButton.Foreground = Brushes.WhiteSmoke;
            excerptButton.Padding = new Thickness(12, 4, 12, 4);
            excerptButton.FontFamily = ReaderStyle.Interface;
            excerptButton.FontSize = 13;
            excerptButton.Cursor = Cursors.Hand;
            excerptButton.Focusable = false;
            var frame = new FrameworkElementFactory(typeof(Border));
            frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            frame.SetValue(Border.BorderBrushProperty, Brushes.DimGray);
            frame.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            frame.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            frame.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            frame.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            excerptButton.Template = new ControlTemplate(typeof(Button)) { VisualTree = frame };
            AutomationProperties.SetAutomationId(excerptButton, "SaveExcerpt");
            excerptButton.Visibility = Visibility.Collapsed;
            excerptButton.Click += delegate {
                string text = SelectedBodyText();
                string error = text != null && ExcerptRequested != null ? ExcerptRequested(text) : null;
                if (error != null) {
                    Point position = new Point(excerptButton.Margin.Left, excerptButton.Margin.Top);
                    PlaceExcerptButton(ReaderText.Get("保存失败，点此重试", "Save failed · Retry"), position);
                    excerptButton.ToolTip = error;
                    return;
                }
                ResetExcerpt();
            };
            Children.Add(excerptButton);

            PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                if (excerptButton.IsMouseOver) return;
                excerptButton.Visibility = Visibility.Collapsed;
                pressPoint = e.GetPosition(this);
                dragged = false;
                selectingWords = e.ClickCount > 1 || Keyboard.Modifiers == ModifierKeys.Shift;
            };
            AddHandler(Mouse.MouseMoveEvent, new MouseEventHandler(delegate(object sender, MouseEventArgs e) {
                if (SelectionInProgress && !dragged) dragged = MovedFromPress(e.GetPosition(this));
            }), true);
            // Read the native selection after the text editor processes button-up.
            AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler(EndSelectionGesture), true);
            PreviewMouseWheel += delegate { excerptButton.Visibility = Visibility.Collapsed; };
            PreviewKeyDown += delegate { excerptButton.Visibility = Visibility.Collapsed; };
            LostKeyboardFocus += delegate {
                if (!IsKeyboardFocusWithin) excerptButton.Visibility = Visibility.Collapsed;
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
                if (SelectedBodyText() != null) ShowExcerptButton(point);
            } else if (Paged && Keyboard.Modifiers == ModifierKeys.None && PageClicked != null) {
                PageClicked(point);
            }
        }

        internal string SelectedBodyText()
        {
            TextSelection selection = ActiveSelection;
            if (currentChapter == null || selection == null || selection.IsEmpty) return null;
            TextPointer start = selection.Start, end = selection.End;
            if (start.CompareTo(body.ContentStart) < 0) start = body.ContentStart;
            if (end.CompareTo(body.ContentEnd) > 0) end = body.ContentEnd;
            if (start.CompareTo(end) >= 0) return null;
            string text = new TextRange(start, end).Text.TrimEnd('\r', '\n');
            return String.IsNullOrWhiteSpace(text) ? null : text;
        }

        private void ShowExcerptButton(Point point)
        {
            PlaceExcerptButton(ReaderText.Get("摘抄", "Save excerpt"), new Point(point.X, point.Y + 8));
        }

        private void PlaceExcerptButton(string label, Point position)
        {
            excerptButton.ToolTip = null;
            excerptButton.Content = label;
            excerptButton.Margin = new Thickness(0);
            excerptButton.Visibility = Visibility.Visible;
            excerptButton.Measure(new Size(Double.PositiveInfinity, Double.PositiveInfinity));
            Size size = excerptButton.DesiredSize;
            double x = Math.Max(0, Math.Min(position.X, ActualWidth - size.Width));
            double y = position.Y + size.Height <= ActualHeight ? position.Y : position.Y - size.Height - 16;
            excerptButton.Margin = new Thickness(x, Math.Max(0, Math.Min(y, ActualHeight - size.Height)), 0, 0);
        }

        private void ResetExcerpt()
        {
            pressPoint = null;
            excerptButton.Visibility = Visibility.Collapsed;
            var selection = ActiveSelection;
            if (selection != null && !selection.IsEmpty) selection.Select(selection.Start, selection.Start);
        }
    }
}

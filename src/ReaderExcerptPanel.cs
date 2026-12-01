using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;

namespace FloatLeaf
{
    internal static partial class ReaderPanels
    {
        internal static FrameworkElement Excerpts(IList<ExcerptStore.BookGroup> books,
            string currentBookPath, bool readingBook, Action<ExcerptStore.BookGroup, ExcerptStore.Entry> openPassage, Action close)
        {
            var page = Page(ReaderText.Get("摘抄本", "Notebook"), close);
            var body = new DockPanel { Margin = new Thickness(17, 1, 10, 8) };
            page.Children.Add(body);
            if (books.Count == 0) {
                var empty = Label(ReaderText.Get("在正文里拖选文字，点「摘抄」保存第一段。",
                    "Select a passage in the book and choose Save excerpt."), 13, "PanelMuted");
                empty.TextWrapping = TextWrapping.Wrap;
                empty.Margin = new Thickness(0, 8, 7, 0);
                empty.VerticalAlignment = VerticalAlignment.Top;
                body.Children.Add(empty);
                return page;
            }

            var current = readingBook ? books.FirstOrDefault(book =>
                String.Equals(book.BookPath, currentBookPath, StringComparison.OrdinalIgnoreCase)) : null;
            ShowNotebookView(body, books, current, openPassage);
            return page;
        }

        private static void ShowNotebookView(DockPanel body, IList<ExcerptStore.BookGroup> books,
            ExcerptStore.BookGroup selected, Action<ExcerptStore.BookGroup, ExcerptStore.Entry> openPassage)
        {
            body.Children.Clear();
            if (selected != null) {
                var bar = new DockPanel { Margin = new Thickness(0, 1, 6, 8) };
                var back = ActionButton(body, ReaderText.Get("‹ 书目", "‹ Books"), "ExcerptBooks");
                back.Margin = new Thickness(0, 0, 9, 0);
                back.Click += delegate {
                    ShowNotebookView(body, books, null, openPassage);
                    body.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                };
                DockPanel.SetDock(back, Dock.Left);
                bar.Children.Add(back);
                var title = Label(selected.Title, 14, "PanelInk");
                title.FontWeight = FontWeights.Medium;
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                title.ToolTip = selected.Title;
                bar.Children.Add(title);
                DockPanel.SetDock(bar, Dock.Top);
                body.Children.Add(bar);

                var passages = (ItemsControl)XamlReader.Parse(ExcerptList);
                AutomationProperties.SetName(passages, selected.Title);
                AutomationProperties.SetAutomationId(passages, "ExcerptEntries");
                if (String.IsNullOrWhiteSpace(selected.BookPath)) {
                    passages.ItemTemplate = (DataTemplate)XamlReader.Parse(SavedTextTemplate);
                } else {
                    passages.Resources["ExcerptTargetHint"] = ReaderText.Get("回到原文", "Go to passage");
                    passages.AddHandler(Button.ClickEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs e) {
                        var button = e.OriginalSource as Button;
                        var entry = button == null ? null : button.DataContext as ExcerptStore.Entry;
                        if (entry != null) openPassage(selected, entry);
                    }));
                }
                passages.ItemsSource = selected.Entries;
                body.Children.Add(passages);
                return;
            }

            var rows = new StackPanel();
            var titles = books.ToLookup(book => book.Title, StringComparer.CurrentCultureIgnoreCase);
            foreach (var book in books) {
                string name = book.Title;
                if (!String.IsNullOrWhiteSpace(book.BookPath) && titles[book.Title].Skip(1).Any()) {
                    string file = Path.GetFileName(book.BookPath);
                    if (titles[book.Title].Any(other => other != book &&
                        String.Equals(Path.GetFileName(other.BookPath), file, StringComparison.OrdinalIgnoreCase)))
                        file = book.BookPath;
                    name += " · " + file;
                }
                var button = ActionButton(body, "", "ExcerptBook" + rows.Children.Count);
                var row = new DockPanel();
                int count = book.Entries.Count;
                var total = Label(String.Format(ReaderText.Get("{0} 条", count == 1 ? "{0} excerpt" : "{0} excerpts"), count), 11, "PanelMuted");
                total.Margin = new Thickness(8, 0, 0, 0);
                DockPanel.SetDock(total, Dock.Right);
                row.Children.Add(total);
                var title = Label(name, 13, "PanelInk");
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                row.Children.Add(title);
                button.Content = row;
                button.ToolTip = name;
                button.Margin = new Thickness(0, 0, 4, 4);
                AutomationProperties.SetName(button, name + " · " + total.Text);
                button.Click += delegate {
                    ShowNotebookView(body, books, book, openPassage);
                    body.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                };
                rows.Children.Add(button);
            }
            var scroller = new ScrollViewer {
                Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false
            };
            scroller.SetResourceReference(FrameworkElement.StyleProperty, "PanelScroll");
            body.Children.Add(scroller);
        }

        private const string SavedTextTemplate = @"
<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
  <StackPanel Margin='5,5,11,12'>
    <TextBlock Text='{Binding ChapterTitle}' Foreground='{DynamicResource PanelMuted}' FontSize='11' TextWrapping='Wrap'/>
    <TextBox Text='{Binding Text, Mode=OneWay}' IsReadOnly='True' TextWrapping='Wrap' Padding='0' Margin='0,3,0,0'
             FontSize='14' Background='Transparent' BorderThickness='0' Foreground='{DynamicResource PanelInk}'/>
  </StackPanel>
</DataTemplate>";

        private const string ExcerptList = @"
<ItemsControl xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
              xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
              VirtualizingPanel.IsVirtualizing='True' VirtualizingPanel.VirtualizationMode='Recycling' VirtualizingPanel.ScrollUnit='Pixel'>
  <ItemsControl.Template><ControlTemplate TargetType='ItemsControl'>
    <ScrollViewer Style='{DynamicResource PanelScroll}' CanContentScroll='True'
                  VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled'>
      <ItemsPresenter/>
    </ScrollViewer>
  </ControlTemplate></ItemsControl.Template>
  <ItemsControl.ItemsPanel><ItemsPanelTemplate><VirtualizingStackPanel/></ItemsPanelTemplate></ItemsControl.ItemsPanel>
  <ItemsControl.ItemTemplate><DataTemplate>
    <Button AutomationProperties.AutomationId='OpenExcerpt' AutomationProperties.Name='{Binding Text}'
            AutomationProperties.HelpText='{DynamicResource ExcerptTargetHint}' ToolTip='{DynamicResource ExcerptTargetHint}'
            HorizontalContentAlignment='Stretch' Margin='0,0,6,5' Cursor='Hand' FocusVisualStyle='{x:Null}'>
      <Button.Template><ControlTemplate TargetType='Button'>
        <Border x:Name='row' Background='Transparent' BorderBrush='{DynamicResource PanelEdge}'
                BorderThickness='0,0,0,1' CornerRadius='3' Padding='5,5,5,9'>
          <ContentPresenter HorizontalAlignment='Stretch'/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='row' Property='Background' Value='{DynamicResource PanelHover}'/></Trigger>
          <Trigger Property='IsKeyboardFocused' Value='True'>
            <Setter TargetName='row' Property='Background' Value='{DynamicResource PanelHover}'/>
            <Setter TargetName='row' Property='BorderBrush' Value='{DynamicResource PanelMuted}'/>
          </Trigger>
          <Trigger Property='IsPressed' Value='True'><Setter TargetName='row' Property='Background' Value='{DynamicResource PanelPressed}'/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Button.Template>
      <StackPanel>
        <DockPanel>
          <TextBlock DockPanel.Dock='Right' Text='→' Foreground='{DynamicResource PanelMuted}' Margin='6,0,0,0'/>
          <TextBlock Text='{Binding ChapterTitle}' Foreground='{DynamicResource PanelMuted}' FontSize='11' TextWrapping='Wrap'/>
        </DockPanel>
        <TextBlock Text='{Binding Text}' Foreground='{DynamicResource PanelInk}' FontSize='14' LineHeight='22'
                   Margin='0,3,0,0' TextWrapping='Wrap'/>
      </StackPanel>
    </Button>
  </DataTemplate></ItemsControl.ItemTemplate>
</ItemsControl>";
    }
}

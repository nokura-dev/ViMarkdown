using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace ViMarkdown;

public sealed partial class MainWindow
{
    private async System.Threading.Tasks.Task ShowTrash()
    {
        var dialog = new Window
        {
            Title = "ごみ箱", Width = 680, Height = 460, MinWidth = 420, MinHeight = 300,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = WorkspaceColors.Editor, Foreground = WorkspaceColors.Text
        };
        var layout = new DockPanel { Margin = new Thickness(12) };
        var help = new TextBlock { Text = "ごみ箱に移してから30日経過したページと図面は、アプリ起動時に完全削除されます。", TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(help, Dock.Top); layout.Children.Add(help);
        var kind = new ComboBox
        {
            ItemsSource = new[] { "ページ", "図面" }, SelectedIndex = 0,
            Margin = new Thickness(0, 0, 0, 10)
        };
        Avalonia.Automation.AutomationProperties.SetName(kind, "ごみ箱の種類");
        DockPanel.SetDock(kind, Dock.Top); layout.Children.Add(kind);
        var footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var restore = new Button { Content = "復元", IsEnabled = false };
        var delete = new Button { Content = "削除", IsEnabled = false };
        var close = new Button { Content = "閉じる" };
        footer.Children.Add(restore); footer.Children.Add(delete); footer.Children.Add(close);
        DockPanel.SetDock(footer, Dock.Bottom); layout.Children.Add(footer);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,2*"), ColumnSpacing = 12 };
        var list = new ListBox { Name = "TrashPages", Background = WorkspaceColors.Pages, Foreground = WorkspaceColors.Text };
        var details = new DockPanel();
        var date = new TextBlock { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(date, Dock.Top); details.Children.Add(date);
        var body = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Background = WorkspaceColors.Editor, Foreground = WorkspaceColors.Text };
        details.Children.Add(body);
        Grid.SetColumn(details, 1); grid.Children.Add(list); grid.Children.Add(details); layout.Children.Add(grid);
        void RefreshDetails()
        {
            var page = list.SelectedItem as WorkspaceItem;
            var diagram = list.SelectedItem as StoredDiagram;
            restore.IsEnabled = page is not null || diagram is not null;
            delete.IsVisible = kind.SelectedIndex == 0;
            delete.IsEnabled = page is not null;
            var deleted = page?.DeletedAt ?? diagram?.DeletedAt;
            date.Text = deleted is { } timestamp
                ? "削除日: " + timestamp.ToLocalTime().ToString(PageNaming.TimestampFormat)
                : "ごみ箱は空です";
            body.Text = diagram is null ? page?.Body ?? "" : $"{diagram.Name}\n図面ID  {diagram.Id}";
        }

        void Reload()
        {
            if (kind.SelectedIndex == 1) list.ItemsSource = _store.TrashedDiagrams();
            else list.ItemsSource = _store.TrashItems();
            list.SelectedIndex = list.ItemCount > 0 ? 0 : -1;
            RefreshDetails();
        }

        kind.SelectionChanged += (_, _) => Reload();
        list.SelectionChanged += (_, _) => RefreshDetails();
        restore.Click += (_, _) =>
        {
            try
            {
                if (list.SelectedItem is WorkspaceItem page)
                {
                    _store.Restore(page.Id);
                    ReloadLists();
                }
                else if (list.SelectedItem is StoredDiagram diagram)
                {
                    _store.RestoreDiagram(diagram.Id);
                    RefreshDiagramPreviews();
                }
                Reload();
            }
            catch (Exception ex) { date.Text = "復元失敗: " + ex.Message; }
        };
        close.Click += (_, _) => dialog.Close();
        delete.Click += (_, _) =>
        {
            if (list.SelectedItem is not WorkspaceItem page) return;
            try { _store.PermanentlyDelete(page.Id); Reload(); }
            catch (Exception ex) { date.Text = "削除失敗: " + ex.Message; }
        };
        dialog.Content = layout;
        Reload();
        await dialog.ShowDialog(this);
    }
}

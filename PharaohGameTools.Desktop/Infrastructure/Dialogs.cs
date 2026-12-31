using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace PharaohGameTools.Desktop.Infrastructure;

public enum DialogResult
{
    None,
    Primary,
    Secondary
}

/// <summary>
/// Small modal dialogs built on plain windows, so they work the same on every desktop platform.
/// </summary>
public static class Dialogs
{
    public static Task ShowMessageAsync(Visual owner, string title, string message)
    {
        return ShowAsync(owner, title, CreateMessageContent(message), primaryText: null, secondaryText: null, closeText: "OK");
    }

    public static Task<DialogResult> AskAsync(
        Visual owner,
        string title,
        string message,
        string primaryText,
        string? secondaryText = null,
        string closeText = "Cancel")
    {
        return ShowAsync(owner, title, CreateMessageContent(message), primaryText, secondaryText, closeText);
    }

    public static async Task<bool?> AskWithCheckBoxAsync(
        Visual owner,
        string title,
        string message,
        string checkBoxText,
        bool isChecked,
        string primaryText,
        string closeText = "Cancel")
    {
        var checkBox = new CheckBox { Content = checkBoxText, IsChecked = isChecked, Margin = new Thickness(0, 12, 0, 0) };
        var content = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                checkBox
            }
        };

        DialogResult result = await ShowAsync(owner, title, content, primaryText, null, closeText);
        return result == DialogResult.Primary ? checkBox.IsChecked == true : null;
    }

    public static Task<DialogResult> ShowReportAsync(
        Visual owner,
        string title,
        string introduction,
        string report,
        string? primaryText,
        string closeText)
    {
        var reportBox = new TextBox
        {
            Text = report,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = (FontFamily?)Application.Current?.FindResource("MonospaceFont") ?? FontFamily.Default,
            Width = 720,
            Height = 360,
            Margin = new Thickness(0, 10, 0, 0)
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(reportBox, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(reportBox, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);

        var content = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = introduction, TextWrapping = TextWrapping.Wrap },
                reportBox
            }
        };

        return ShowAsync(owner, title, content, primaryText, null, closeText, maxContentWidth: 760);
    }

    public static async Task<DialogResult> ShowAsync(
        Visual owner,
        string title,
        Control content,
        string? primaryText,
        string? secondaryText,
        string? closeText,
        double maxContentWidth = 620)
    {
        Window? ownerWindow = GetOwnerWindow(owner);
        DialogResult result = DialogResult.None;
        var dialog = CreateDialogWindow(title);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8
        };

        void AddButton(string? text, DialogResult value, bool isDefault, bool isCancel)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            var button = new Button
            {
                Content = text,
                MinWidth = 96,
                IsDefault = isDefault,
                IsCancel = isCancel,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            if (isDefault)
            {
                button.Classes.Add("accent");
            }

            button.Click += (_, _) =>
            {
                result = value;
                dialog.Close();
            };
            buttons.Children.Add(button);
        }

        AddButton(primaryText, DialogResult.Primary, isDefault: true, isCancel: false);
        AddButton(secondaryText, DialogResult.Secondary, isDefault: false, isCancel: false);
        AddButton(closeText, DialogResult.None, isDefault: string.IsNullOrEmpty(primaryText), isCancel: true);

        dialog.Content = BuildFrame(title, content, buttons, maxContentWidth);
        await ShowDialogWindowAsync(dialog, ownerWindow);
        return result;
    }

    /// <summary>
    /// Shows a non-closable progress window while <paramref name="work"/> runs on a worker thread.
    /// </summary>
    public static async Task RunWithProgressAsync(
        Visual owner,
        string title,
        string message,
        Action<IProgress<ExportProgressInfo>> work)
    {
        Window? ownerWindow = GetOwnerWindow(owner);
        var progressBar = new ProgressBar { Minimum = 0, Maximum = 100, Height = 8, Width = 420 };
        var percentText = new TextBlock { Text = "0 %", Margin = new Thickness(0, 10, 0, 0) };
        var detailText = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Opacity = 0.82, Margin = new Thickness(0, 6, 0, 0) };
        var content = new StackPanel { Children = { progressBar, percentText, detailText } };

        var dialog = CreateDialogWindow(title);
        bool finished = false;
        dialog.Closing += (_, e) => e.Cancel = !finished;
        dialog.Content = BuildFrame(title, content, new Panel(), 460);

        var progress = new Progress<ExportProgressInfo>(update =>
        {
            double percent = Math.Clamp(update.Percent, 0, 100);
            progressBar.Value = percent;
            percentText.Text = $"{percent:0} %";
            detailText.Text = update.StageText;
        });

        Task showTask = ShowDialogWindowAsync(dialog, ownerWindow);
        try
        {
            await Task.Run(() => work(progress));
        }
        finally
        {
            finished = true;
            dialog.Close();
            await showTask;
        }
    }

    public static Window? GetOwnerWindow(Visual owner)
    {
        return TopLevel.GetTopLevel(owner) as Window;
    }

    private static Window CreateDialogWindow(string title)
    {
        return new Window
        {
            Title = title,
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            MinWidth = 320
        };
    }

    private static Control BuildFrame(string title, Control content, Control buttons, double maxContentWidth)
    {
        var scroller = new ScrollViewer
        {
            Content = content,
            MaxHeight = 560,
            MaxWidth = maxContentWidth,
            Margin = new Thickness(0, 12, 0, 16),
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
        };

        var root = new DockPanel { Margin = new Thickness(20, 16) };
        var heading = new TextBlock { Text = title, Classes = { "title" } };
        DockPanel.SetDock(heading, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(heading);
        root.Children.Add(buttons);
        root.Children.Add(scroller);
        return root;
    }

    private static Control CreateMessageContent(string message)
    {
        return new SelectableTextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            MinWidth = 280
        };
    }

    private static async Task ShowDialogWindowAsync(Window dialog, Window? owner)
    {
        if (owner != null && owner.IsVisible)
        {
            await dialog.ShowDialog(owner);
            return;
        }

        var closed = new TaskCompletionSource();
        dialog.Closed += (_, _) => closed.TrySetResult();
        dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        dialog.Show();
        await closed.Task;
    }
}

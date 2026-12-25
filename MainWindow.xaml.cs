using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.ComponentModel;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.UI;

namespace WslCompact;

public sealed partial class MainWindow : Window
{
    private List<Distribution> disks = [];
    private Distribution? current;
    private readonly List<string> log = [];
    private bool busy;
    private bool working;
    private bool dialogOpen;
    private bool builtIn;
    private static Color RGB(byte r, byte g, byte b) => Color.FromArgb(255, r, g, b);
    private static SolidColorBrush Brush(byte r, byte g, byte b) => new(RGB(r,g,b));

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragRegion);
        var title = AppWindow.TitleBar;
        title.ButtonForegroundColor = Colors.White;
        title.ButtonBackgroundColor = Colors.Transparent;
        title.ButtonInactiveBackgroundColor = Colors.Transparent;
        title.ButtonHoverBackgroundColor = RGB(47,53,65);
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        double scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96d;
        int w = Math.Min(area.Width, (int)(1010 * scale)), h = Math.Min(area.Height, (int)(670 * scale));
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width-w)/2, area.Y + (area.Height-h)/2, w,h));
        AppWindow.Closing += (_, e) =>
        {
            if (working) { e.Cancel = true; Status("You can close the window once compaction finishes."); }
        };
        Root.Loaded += async (_, _) => await Refresh();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private void ViewportChanged(object sender, SizeChangedEventArgs e)
    {
        Body.Width = Math.Max(780, e.NewSize.Width - 64);
    }

    private void Status(string text)
    {
        StatusText.Text = text;
        ToolTipService.SetToolTip(StatusText, text);
        log.Insert(0, $"{DateTime.Now:HH:mm:ss}    {text}");
        if (log.Count > 200) log.RemoveAt(log.Count-1);
    }

    private void Report(string title, string message, InfoBarSeverity level)
    {
        Notice.Title = title;
        Notice.Message = message;
        Notice.Severity = level;
        Notice.IsOpen = true;
        // The notice sits below the details and can be outside the visible area.
        Notice.UpdateLayout();
        Notice.StartBringIntoView();
        Status(title + " · " + message);
    }

    private void SetBusy(bool value)
    {
        busy = value;
        RefreshButton.IsEnabled = !value;
        foreach (var button in Picker.Children.OfType<Button>()) button.IsEnabled = !value;
        InspectButton.IsEnabled = CompactButton.IsEnabled = !value && current is { BlockReason:null };
        Progress.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        StatusDot.Fill = value ? Brush(179,161,253) : Brush(105,227,193);
    }

    private async Task Refresh(bool preserveNotice = false)
    {
        if (busy) return;
        if (!preserveNotice) Notice.IsOpen = false;
        SetBusy(true);
        Status("Looking for WSL distributions…");
        try
        {
            disks = await Inventory.Read();
            builtIn = disks.Count > 0 && await Inventory.HasCompact();
            current = disks.FirstOrDefault(d => d.Id == current?.Id) ?? disks.FirstOrDefault();
            EmptyText.Text = "No WSL distributions found.";
            Render();
            if (current is { Running:true, BlockReason:null } d)
            {
                try { d.Used = await Inventory.Usage(d); }
                catch (Exception e) { Status($"Could not read disk usage · {e.Message}"); }
                RenderDetails();
            }
            Status($"Distributions: {disks.Count}  ·  Running: {disks.Count(d => d.Running)}  ·  Updated {DateTime.Now:HH:mm:ss}");
        }
        catch (Exception e)
        {
            disks = [];
            current = null;
            EmptyText.Text = "Could not load distributions.\nCheck WSL and select Refresh.";
            Render();
            Report("Scan failed", e.Message, InfoBarSeverity.Error);
        }
        finally { SetBusy(false); }
    }

    private void Render()
    {
        CountLabel.Text = disks.Count.ToString();
        Picker.Children.Clear();
        foreach (var disk in disks)
        {
            bool chosen = current == disk;
            var row = new Grid { ColumnSpacing=12 };
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new() { Width = new GridLength(1,GridUnitType.Star) });
            var icon = new Border
            {
                CornerRadius = new(10), Width=40, Height=40, VerticalAlignment=VerticalAlignment.Center,
                Background = chosen ? Brush(43,76,72) : Brush(48,54,66),
                Child = new FontIcon { Glyph="\uE756", FontSize=20, Foreground=chosen ? Brush(105,227,193) : Brush(198,205,218) }
            };
            row.Children.Add(icon);
            var info = new StackPanel { Spacing=5 };
            Grid.SetColumn(info,1);
            info.Children.Add(new TextBlock { Text=disk.Name, FontSize=15, FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,
                TextTrimming=TextTrimming.CharacterEllipsis });
            var line = new StackPanel { Orientation=Orientation.Horizontal, Spacing=7 };
            line.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse { Width=7, Height=7, Fill=disk.Running ? Brush(105,227,193) : Brush(145,154,170) });
            line.Children.Add(new TextBlock { Text=$"{disk.State}  ·  {Inventory.Format(disk.Size)}", FontSize=12, Foreground=Brush(191,201,214) });
            info.Children.Add(line);
            row.Children.Add(info);
            var button = new Button
            {
                Content=row, HorizontalAlignment=HorizontalAlignment.Stretch, HorizontalContentAlignment=HorizontalAlignment.Stretch,
                Background=chosen ? Brush(29,49,49) : Brush(28,32,41),
                BorderBrush=chosen ? Brush(98,212,184) : Brush(48,54,64),
                CornerRadius=new(12), Padding=new(15,16,12,16)
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, $"{disk.Name} {disk.State} {Inventory.Format(disk.Size)}");
            button.Click += async (_,_) =>
            {
                if (busy || current == disk) return;
                current = disk;
                Notice.IsOpen = false;
                Render();
                SetBusy(false);
                if (disk is { Running:true, Used:null, BlockReason:null }) await Analyze(disk);
            };
            Picker.Children.Add(button);
        }
        RenderDetails();
    }

    private void RenderDetails()
    {
        var d = current;
        EmptyText.Visibility = d == null ? Visibility.Visible : Visibility.Collapsed;
        Detail.Visibility = d == null ? Visibility.Collapsed : Visibility.Visible;
        if (d == null) return;
        NameLabel.Text = d.Name;
        VersionLabel.Text = $"WSL {d.Version}";
        var size = d.Size;
        string[] parts = Inventory.Format(size).Split(' ');
        SizeLabel.Text = parts[0];
        SizeUnit.Text = parts.Length > 1 ? parts[^1] : "";
        bool measured = d.Used.HasValue && size > 0;
        double ratio = measured ? Math.Clamp((double)d.Used!.Value / size!.Value, 0, 1) : 0;
        UsedBar.Visibility = measured ? Visibility.Visible : Visibility.Collapsed;
        GapBar.Visibility = UsedBar.Visibility;
        UsedColumn.Width = new(ratio,GridUnitType.Star);
        GapColumn.Width = new(1-ratio,GridUnitType.Star);
        UsageLabel.Text = Inventory.Format(d.Used);
        GapLabel.Text = measured ? Inventory.Format(Math.Max(0,size!.Value - d.Used!.Value)) : "—";
        EstimateNote.Text = d.BlockReason ?? (measured ? "Estimated from the file size minus Linux usage. Actual savings may vary."
            : d.Running ? "Select Analyze to check Linux disk usage." : "Start this distribution to analyze disk usage.");
        PathLabel.Text = d.Disk ?? "No disk path available";
        ToolTipService.SetToolTip(PathLabel, PathLabel.Text);
        CopyButton.IsEnabled = d.Disk != null;
    }

    private async Task<bool> Dialog(string title, object content, string primary = "")
    {
        if (dialogOpen) return false;
        dialogOpen = true;
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot=Root.XamlRoot, RequestedTheme=ElementTheme.Dark, Title=title, Content=content,
                PrimaryButtonText=primary, CloseButtonText=primary.Length == 0 ? "Close" : "Cancel",
                DefaultButton=ContentDialogButton.Close
            };
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        finally { dialogOpen = false; }
    }

    private async Task Analyze(Distribution disk)
    {
        SetBusy(true);
        Status($"Analyzing {disk.Name}…");
        try
        {
            var d = await Inventory.Check(disk.Id,disk.Identity);
            if (!d.Running && !await Dialog("Start distribution?", $"Start {d.Name} to check Linux disk usage? It may keep running after the analysis.", "Start and analyze"))
            { Status("Analysis canceled"); return; }
            d.Used = await Inventory.Usage(d);
            var updated = await Inventory.Check(d.Id,d.Identity);
            updated.Used = d.Used;
            disks[disks.IndexOf(disk)] = current = updated;
            Render();
            Notice.IsOpen = false;
            Status($"Analysis complete · {d.Name}");
        }
        catch (Exception e) { Report("Analysis failed",e.Message,InfoBarSeverity.Error); }
        finally { SetBusy(false); }
    }

    private async void CompactClick(object sender, RoutedEventArgs args)
    {
        if (busy || current == null) return;
        var d = current;
        var content = new StackPanel { Spacing=14 };
        content.Children.Add(new TextBlock { Text=$"{d.Name}  ·  {Inventory.Format(d.Size)}", FontSize=17,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold });
        content.Children.Add(new TextBlock { Text=d.Disk, TextWrapping=TextWrapping.Wrap, FontSize=12, FontFamily=new FontFamily("Consolas") });
        var trim = new CheckBox { Content=d.Running ? "Trim free blocks before stopping (fstrim)" : "Start, trim free blocks, then stop (fstrim)", IsChecked=true };
        if (!builtIn) content.Children.Add(trim);
        content.Children.Add(new TextBlock { Text=builtIn ? "Your WSL version trims free blocks and compacts the disk itself." : "Some space freed inside Linux can be reclaimed only after a trim. If fstrim is unavailable, compaction will proceed without trimming.", FontSize=12, TextWrapping=TextWrapping.Wrap });
        string warning = d.Running ? "Save your work. All processes in this distribution will stop. It will stay stopped even if you decline the administrator prompt.\n\n"
            : builtIn ? "" : "Trimming starts this distribution briefly and then stops all its processes. Clear the option above to keep it stopped.\n\n";
        content.Children.Add(new TextBlock { Text=warning + "Back up important data first. Windows may ask for administrator access. Keep your PC on and leave this distribution stopped until compaction finishes.", TextWrapping=TextWrapping.Wrap });
        if (!await Dialog("Compact this disk?",content,d.Running ? "Stop and compact" : "Compact disk")) return;
        working = true;
        SetBusy(true);
        Notice.IsOpen = false;
        string result, message;
        InfoBarSeverity level;
        try
        {
            var (before, after, note) = await Compaction.Start(d,builtIn,trim.IsChecked == true,Status);
            result = $"Compaction complete · {d.Name}";
            message = $"{Inventory.Format(before)} → {Inventory.Format(after)}  ·  {Inventory.Format(Math.Max(0,before-after))} reclaimed";
            if (note != null) message += " · " + note;
            level = note != null ? InfoBarSeverity.Warning : InfoBarSeverity.Success;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        { result="Compaction canceled"; message="The administrator prompt was canceled."; level=InfoBarSeverity.Warning; }
        catch (Exception e) { result="Compaction failed"; message=e.Message; level=InfoBarSeverity.Error; }
        finally { working=false; SetBusy(false); }
        await Refresh(true);
        Report(result,message,level);
    }

    private async void RefreshClick(object sender,RoutedEventArgs args) => await Refresh();
    private async void InspectClick(object sender,RoutedEventArgs args)
    {
        if (!busy && current != null) await Analyze(current);
    }

    private void CopyClick(object sender,RoutedEventArgs args)
    {
        if (current?.Disk == null) return;
        try
        {
            var data = new DataPackage();
            data.SetText(current.Disk);
            Clipboard.SetContent(data);
            Clipboard.Flush();
            Status("Disk path copied");
        }
        catch (Exception e) { Status(e.Message); }
    }

    private async void LogClick(object sender,RoutedEventArgs args)
    {
        var text = new TextBlock { Text=string.Join("\n\n", log), TextWrapping=TextWrapping.Wrap, IsTextSelectionEnabled=true, FontSize=13 };
        await Dialog("Activity log",new ScrollViewer { Content=text, MaxHeight=350, MinWidth=350 });
    }
}

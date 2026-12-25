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
            if (working) { e.Cancel = true; Status("압축 작업이 완료된 후 창을 닫을 수 있습니다."); }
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
        Status("WSL 배포판 검색 중");
        try
        {
            disks = await Inventory.Read();
            current = disks.FirstOrDefault(d => d.Id == current?.Id) ?? disks.FirstOrDefault();
            EmptyText.Text = "등록된 WSL 배포판이 없습니다.";
            Render();
            if (current is { Running:true, BlockReason:null } d)
            {
                try { d.Used = await Inventory.Usage(d); }
                catch (Exception e) { Status($"사용량 분석 실패 · {e.Message}"); }
                RenderDetails();
            }
            Status($"배포판 {disks.Count}개  ·  실행 중 {disks.Count(d => d.Running)}개  ·  {DateTime.Now:HH:mm:ss} 업데이트");
        }
        catch (Exception e)
        {
            disks = [];
            current = null;
            EmptyText.Text = "배포판을 불러오지 못했습니다.\nWSL 상태를 확인한 뒤 새로 고침을 누르세요.";
            Render();
            Report("검색 실패", e.Message, InfoBarSeverity.Error);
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
        EstimateNote.Text = d.BlockReason ?? (measured ? "파일 크기와 Linux 사용량의 차이입니다. 실제 회수량은 다를 수 있습니다."
            : d.Running ? "사용량 분석을 누르면 Linux 사용량을 확인할 수 있습니다." : "사용량을 분석하려면 이 배포판을 시작해야 합니다.");
        PathLabel.Text = d.Disk ?? "사용 가능한 디스크 경로 없음";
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
                PrimaryButtonText=primary, CloseButtonText=primary.Length == 0 ? "닫기" : "취소",
                DefaultButton=ContentDialogButton.Close
            };
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        finally { dialogOpen = false; }
    }

    private async Task Analyze(Distribution disk)
    {
        SetBusy(true);
        Status($"{disk.Name} 사용량 분석 중");
        try
        {
            var d = await Inventory.Check(disk.Id,disk.Identity);
            if (!d.Running && !await Dialog("배포판 시작", $"{d.Name}을 시작하고 Linux 사용량을 읽습니다. 분석 후에도 배포판은 실행 상태로 남을 수 있습니다.", "시작 및 분석"))
            { Status("분석 취소됨"); return; }
            d.Used = await Inventory.Usage(d);
            var updated = await Inventory.Check(d.Id,d.Identity);
            updated.Used = d.Used;
            disks[disks.IndexOf(disk)] = current = updated;
            Render();
            Notice.IsOpen = false;
            Status($"{d.Name} 분석 완료");
        }
        catch (Exception e) { Report("분석 실패",e.Message,InfoBarSeverity.Error); }
        finally { SetBusy(false); }
    }

    private async void CompactClick(object sender, RoutedEventArgs args)
    {
        if (busy || current == null) return;
        var d = current;
        var content = new StackPanel { Spacing=14 };
        content.Children.Add(new TextBlock { Text=$"{d.Name}  ·  {Inventory.Format(d.Size)}", FontSize=17,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold });
        content.Children.Add(new TextBlock { Text=d.Disk, TextWrapping=TextWrapping.Wrap, FontSize=12, FontFamily=new FontFamily("Consolas") });
        var trim = new CheckBox { Content=d.Running ? "종료 전에 빈 블록 정리 (fstrim)" : "배포판을 시작해 빈 블록 정리 후 종료 (fstrim)", IsChecked=d.Running };
        content.Children.Add(trim);
        content.Children.Add(new TextBlock { Text="fstrim이 없으면 빈 블록 정리를 건너뛰고 압축합니다.", FontSize=12, TextWrapping=TextWrapping.Wrap });
        string warning = d.Running ? "이 배포판의 모든 프로세스를 종료합니다. 작업을 저장하세요. 관리자 권한을 거부해도 배포판은 종료된 상태로 남습니다.\n\n"
            : "기본값은 중지 상태에서 바로 압축합니다. 위 옵션을 선택하면 배포판을 잠시 시작한 뒤 모든 프로세스를 종료합니다.\n\n";
        content.Children.Add(new TextBlock { Text=warning + "중요한 데이터는 미리 백업하세요. 디스크 접근에 필요하면 관리자 권한을 요청합니다. 완료 전에는 이 배포판을 시작하거나 PC를 끄지 마세요.", TextWrapping=TextWrapping.Wrap });
        if (!await Dialog("디스크를 압축할까요?",content,d.Running ? "종료 후 압축" : "압축 시작")) return;
        working = true;
        SetBusy(true);
        Notice.IsOpen = false;
        string result, message;
        InfoBarSeverity level;
        try
        {
            var (before, after, missing) = await Compaction.Start(d,trim.IsChecked == true,Status);
            result = $"{d.Name} 압축 완료";
            message = $"{Inventory.Format(before)} → {Inventory.Format(after)}  ·  {Inventory.Format(Math.Max(0,before-after))} 회수";
            if (missing) message += " · fstrim이 없어 빈 블록 정리를 건너뛰었습니다.";
            level = missing ? InfoBarSeverity.Warning : InfoBarSeverity.Success;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        { result="압축 취소됨"; message="관리자 권한 요청이 취소되었습니다."; level=InfoBarSeverity.Warning; }
        catch (Exception e) { result="압축 실패"; message=e.Message; level=InfoBarSeverity.Error; }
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
            Status("디스크 경로를 복사했습니다.");
        }
        catch (Exception e) { Status(e.Message); }
    }

    private async void LogClick(object sender,RoutedEventArgs args)
    {
        var text = new TextBlock { Text=string.Join("\n\n", log), TextWrapping=TextWrapping.Wrap, IsTextSelectionEnabled=true, FontSize=13 };
        await Dialog("작업 기록",new ScrollViewer { Content=text, MaxHeight=350, MinWidth=350 });
    }
}

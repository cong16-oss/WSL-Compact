using Microsoft.Win32;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace WslCompact;

internal sealed record Distribution(Guid Id, string Name, int Version, string? Disk, bool Running)
{
    public long? Size => Disk != null && File.Exists(Disk) ? new FileInfo(Disk).Length : null;
    public long? Used { get; set; }
    public string Identity => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{Id:D}\0{Name}\0{Disk}")));
    public string State => Running ? "실행 중" : "중지됨";
    public string? BlockReason => Version != 2 ? "WSL 2에서만 디스크를 압축할 수 있습니다."
        : Size == null ? "등록된 로컬 VHDX 파일을 찾을 수 없습니다."
        : (File.GetAttributes(Disk!) & (FileAttributes.ReparsePoint | FileAttributes.ReadOnly |
           FileAttributes.Compressed | FileAttributes.Encrypted)) != 0
            ? "읽기 전용, 링크, 압축 또는 암호화된 파일은 지원하지 않습니다." : null;
}

internal static class Inventory
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Lxss";
    private static readonly string Wsl = Path.Combine(Environment.SystemDirectory, "wsl.exe");

    public static string Format(long? n) => n is null ? "—" :
        n == 0 ? "0 B" : n < 1048576 ? $"{n:N0} B" :
        n < 1073741824 ? $"{n / 1048576d:N2} MiB" : $"{n / 1073741824d:N2} GiB";

    public static string? DiskPath(string? folder, string? file)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        if (folder.StartsWith(@"\\?\", StringComparison.Ordinal)) folder = folder[4..];
        if (folder.Length < 3 || !char.IsAsciiLetter(folder[0]) || folder[1..3] != @":\") return null;
        if (string.IsNullOrEmpty(file)) file = "ext4.vhdx";
        if (file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            !file.EndsWith(".vhdx", StringComparison.OrdinalIgnoreCase)) return null;
        return Path.GetFullPath(Path.Combine(folder, file));
    }

    public static async Task<string> Run(int seconds, params string[] args)
    {
        var start = new ProcessStartInfo(Wsl)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        start.Environment["WSL_UTF8"] = "1";
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var p = Process.Start(start) ?? throw new IOException("wsl.exe를 시작하지 못했습니다.");
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        try { await p.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!p.HasExited) p.Kill();
            throw new TimeoutException("WSL 응답 시간이 초과되었습니다. 상태를 확인한 뒤 다시 시도하세요.");
        }
        var result = (await stdout).Replace("\0", "").Trim();
        var error = (await stderr).Replace("\0", "").Trim();
        if (p.ExitCode != 0)
            throw new IOException(error.Length > 0 ? error : result.Length > 0 ? result : $"WSL 오류 ({p.ExitCode})");
        return result;
    }

    private static async Task<HashSet<string>> Names(bool running)
    {
        var names = await Run(20, running ? ["--list", "--running", "--quiet"] : ["--list", "--quiet"]);
        return new(names.Split(['\n','\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                   StringComparer.OrdinalIgnoreCase);
    }

    public static async Task<bool> IsRunning(string name) => (await Names(true)).Contains(name);

    public static async Task<List<Distribution>> Read()
    {
        using var registry = Registry.CurrentUser.OpenSubKey(Key);
        if (registry == null || registry.SubKeyCount == 0) return [];
        var names = await Names(false);
        var active = await Names(true);
        List<Distribution> list = [];
        foreach (var key in registry.GetSubKeyNames())
        {
            if (!Guid.TryParse(key, out var id)) continue;
            using var sub = registry.OpenSubKey(key);
            if (sub?.GetValue("DistributionName") is not string name || !names.Contains(name)) continue;
            var version = sub.GetValue("Version") as int? ?? 1;
            var disk = version == 2 ? DiskPath(sub.GetValue("BasePath") as string, sub.GetValue("VhdFileName") as string) : null;
            list.Add(new(id, name, version, disk, active.Contains(name)));
        }
        return list.OrderByDescending(d => d.Size ?? -1).ThenBy(d => d.Name).ToList();
    }

    public static async Task<Distribution> Check(Guid id, string identity)
    {
        var d = (await Read()).SingleOrDefault(x => x.Id == id && x.Identity == identity)
            ?? throw new IOException("배포판 정보가 변경되었습니다. 새로 고침 후 다시 시도하세요.");
        if (d.BlockReason is string reason) throw new IOException(reason);
        return d;
    }

    public static long ParseUsage(string output)
    {
        foreach (var row in output.Split('\n').Reverse())
        {
            var fields = row.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length >= 6 && fields[^1] == "/" &&
                long.TryParse(fields[^4], NumberStyles.None, CultureInfo.InvariantCulture, out var kib))
                return checked(kib * 1024);
        }
        throw new IOException("Linux 루트 파일 시스템 사용량을 읽을 수 없습니다.");
    }

    public static Task<string> Linux(Distribution d, int timeout, params string[] command) =>
        Run(timeout, ["--distribution", d.Name, "--user", "root", "--cd", "/", "--exec", ..command]);

    public static async Task<long> Usage(Distribution d) => ParseUsage(await Linux(d, 30, "df", "-kP", "/"));
}

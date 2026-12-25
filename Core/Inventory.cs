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
    public string State => Running ? "Running" : "Stopped";
    public string? BlockReason => Version != 2 ? "Only WSL 2 disks can be compacted."
        : Size == null ? "Could not find the registered local VHDX file."
        : (File.GetAttributes(Disk!) & (FileAttributes.ReparsePoint | FileAttributes.ReadOnly |
           FileAttributes.Compressed | FileAttributes.Encrypted)) != 0
            ? "Read-only, linked, compressed and encrypted files are unsupported."
        : (File.GetAttributes(Disk!) & FileAttributes.SparseFile) != 0
            ? $"Windows cannot compact sparse disks. To turn sparse mode off, run: wsl --terminate {Name}, wait about a minute, then run: wsl --manage {Name} --set-sparse false" : null;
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
        var (code, result, error) = await Execute(TimeSpan.FromSeconds(seconds), args);
        if (code != 0)
            throw new IOException(error.Length > 0 ? error : result.Length > 0 ? result : $"WSL error ({code})");
        return result;
    }

    public static async Task<(int Code, string Output, string Error)> Execute(TimeSpan limit, params string[] args)
    {
        var start = new ProcessStartInfo(Wsl)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        start.Environment["WSL_UTF8"] = "1";
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var p = Process.Start(start) ?? throw new IOException("Could not start wsl.exe.");
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(limit);
        try { await p.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!p.HasExited) p.Kill();
            throw new TimeoutException("WSL timed out. Check its status and try again.");
        }
        var result = (await stdout).Replace("\0", "").Trim();
        var error = (await stderr).Replace("\0", "").Trim();
        return (p.ExitCode, result, error);
    }

    // Option names are not translated, so the help text shows whether this WSL version can compact disks itself.
    // Help returns a failure code even when it works.
    public static async Task<bool> HasCompact()
    {
        try { return ListsCompact((await Execute(TimeSpan.FromSeconds(20), "--help")).Output); }
        catch (TimeoutException) { return false; }
    }

    public static bool ListsCompact(string help) =>
        help.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Contains("--compact");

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
            ?? throw new IOException("Distribution details changed. Refresh and try again.");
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
        throw new IOException("Could not read Linux root file system usage.");
    }

    public static Task<string> Linux(Distribution d, int timeout, params string[] command) =>
        Run(timeout, ["--distribution", d.Name, "--user", "root", "--cd", "/", "--exec", ..command]);

    public static async Task<long> Usage(Distribution d) => ParseUsage(await Linux(d, 30, "df", "-kP", "/"));
}

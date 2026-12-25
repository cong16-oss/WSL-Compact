using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace WslCompact;

internal static class Compaction
{
    public static async Task<(long Before, long After, string? Warning)> Start(
        Distribution selected, bool builtIn, bool trim, Action<string> status)
    {
        var disk = await Inventory.Check(selected.Id, selected.Identity);
        if (disk.Running != selected.Running) throw new IOException("Distribution state changed. Refresh and try again.");
        var before = disk.Size!.Value;
        string? warning = null;
        if (builtIn)
        {
            if (await BuiltIn(disk, status)) return (before, new FileInfo(disk.Disk!).Length, null);
            // The direct method below must not start or stop anything that the user did not agree to.
            disk = await Inventory.Check(disk.Id, disk.Identity);
            if (disk.Running) throw new IOException(Restarted);
            warning = "WSL could not trim free blocks, so more space may be reclaimable. Check the activity log and try again.";
        }
        else if (disk.Running || trim)
        {
            bool wasStopped = !disk.Running;
            try
            {
                if (trim)
                {
                    if (!disk.Running) status($"Starting {disk.Name} to trim free blocks…");
                    var tool = await Inventory.Linux(disk, 60, "/bin/sh", "-c", FindTrim);
                    if (tool == "missing")
                    {
                        warning = "Skipped trimming because fstrim was unavailable.";
                        status("Skipping trim because fstrim is unavailable.");
                    }
                    else
                    {
                        if (!TrimPaths.Contains(tool)) throw new IOException("Could not verify the fstrim path.");
                        status($"Trimming free blocks ({tool})…");
                        await Inventory.Linux(disk, 600, tool, "/");
                        status("Trim complete");
                    }
                }
                status("Syncing the file system…");
                await Inventory.Linux(disk, 120, "sync");
            }
            catch when (wasStopped)
            {
                // Only this operation started the distribution, so do not leave it running.
                status($"Stopping {disk.Name}…");
                try { await Inventory.Run(60, "--terminate", disk.Name); }
                catch (Exception e) { status($"Could not stop {disk.Name} · {e.Message}"); }
                throw;
            }
            disk = await Inventory.Check(disk.Id, disk.Identity);
            if (disk.Running)
            {
                status($"Stopping {disk.Name}…");
                await Inventory.Run(60, "--terminate", disk.Name);
            }
        }
        status("Checking disk attachment…");
        // Allow the WSL VM to go idle. Probe the file only until Windows releases it.
        if (!await WaitForRelease(disk.Disk!, ReleaseLimit, status))
        {
            var running = (await Inventory.Read()).Where(x => x.Running).Select(x => x.Name).ToArray();
            throw new IOException(running.Length > 0
                ? $"Disk still locked after 120 seconds. Check connected apps and running distributions ({string.Join(", ", running)})."
                : "Disk still locked after 120 seconds with no distributions running. Check Docker Desktop and other WSL clients, then retry.");
        }
        disk = await Inventory.Check(disk.Id, disk.Identity);
        if (disk.Running || !Offline(disk.Disk!))
            throw new IOException(Restarted);

        status("Compacting VHDX · Keep WSL stopped until this finishes");
        int code = await Task.Run(() => CompactOffline(disk.Disk!));
        if (code is 5 or 1314)
        {
            status("Requesting administrator access…");
            code = await Elevated(disk, status);
        }
        if (code == RecheckFailed) throw new IOException("Check the administrator account, distribution registration and disk lock.");
        if (code != 0) throw new Win32Exception(code, $"Compaction failed (0x{code:X8}) · {new Win32Exception(code).Message}");
        return (before, new FileInfo(disk.Disk!).Length, warning);
    }

    private const string Restarted = "The distribution restarted or the disk is in use. Close apps that reconnect automatically and retry.";

    // Newer WSL versions trim and compact a disk themselves, without starting the distribution.
    private static async Task<bool> BuiltIn(Distribution disk, Action<string> status)
    {
        if (disk.Running)
        {
            status("Syncing the file system…");
            await Inventory.Linux(disk, 120, "sync");
            disk = await Inventory.Check(disk.Id, disk.Identity);
            status($"Stopping {disk.Name}…");
            await Inventory.Run(60, "--terminate", disk.Name);
        }
        status("Compacting with WSL · Keep this distribution stopped until this finishes");
        // A large disk can take long, and stopping wsl.exe would not stop the WSL service.
        var (code, output, error) = await Inventory.Execute(Timeout.InfiniteTimeSpan, "--manage", disk.Name, "--compact");
        if (code == 0) return true;
        status($"WSL could not compact the disk · {(error.Length > 0 ? error : output).ReplaceLineEndings(" ")}");
        status("Trying without WSL…");
        return false;
    }

    internal static readonly string[] TrimPaths = ["/usr/sbin/fstrim", "/sbin/fstrim", "/usr/bin/fstrim", "/bin/fstrim"];
    internal static readonly string FindTrim =
        "for p in " + string.Join(" ", TrimPaths) + "; do if [ -x \"$p\" ]; then echo \"$p\"; exit 0; fi; done; echo missing";

    private static readonly TimeSpan ReleaseLimit = TimeSpan.FromSeconds(120);

    internal static async Task<bool> WaitForRelease(string path, TimeSpan limit, Action<string> status)
    {
        var watch = Stopwatch.StartNew();
        int next = 5;
        while (!Offline(path))
        {
            var elapsed = (int)watch.Elapsed.TotalSeconds;
            if (watch.Elapsed >= limit) return false;
            if (elapsed >= next)
            {
                status($"Waiting for Windows to release the disk · {elapsed}s / {(int)limit.TotalSeconds}s");
                next = elapsed + 10;
            }
            await Task.Delay(1000);
        }
        return true;
    }

    private static async Task<int> Elevated(Distribution disk, Action<string> status)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = true, Verb = "runas", WorkingDirectory = AppContext.BaseDirectory
        };
        start.ArgumentList.Add("--compact");
        start.ArgumentList.Add(disk.Id.ToString("D"));
        start.ArgumentList.Add(disk.Identity);
        using var worker = await Task.Run(() => Process.Start(start)) ?? throw new IOException("Could not start the compaction process.");
        status("Compacting VHDX · Keep WSL stopped until this finishes");
        await worker.WaitForExitAsync();
        return worker.ExitCode;
    }

    private const int RecheckFailed = 61001;

    private static bool Offline(string path)
    {
        try
        {
            using var file = File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException e) when ((e.HResult & 0xffff) is 32 or 33) { return false; }
        // Denied access is not a lock. CompactOffline then returns error 5, which triggers the administrator prompt.
        catch (UnauthorizedAccessException) { return true; }
    }

    // The elevated entry point accepts a registered distro ID and a fingerprint, never a path or shell command.
    public static async Task<int> Worker(string[] args)
    {
        try
        {
            if (args.Length != 3 || !Guid.TryParseExact(args[1], "D", out var id) ||
                !new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
                return RecheckFailed;
            var d = await Inventory.Check(id, args[2]);
            // Without file access, the caller could not see a lock, so wait for its release here as well.
            if (d.Running || !await WaitForRelease(d.Disk!, ReleaseLimit, _ => { })) return RecheckFailed;
            d = await Inventory.Check(id, args[2]);
            if (d.Running || !Offline(d.Disk!)) return RecheckFailed;
            return CompactOffline(d.Disk!);
        }
        catch { return RecheckFailed; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StorageType { public uint Device; public Guid Vendor; }

    [StructLayout(LayoutKind.Sequential, Size = 32)]
    private struct OpenParameters { public uint Version, RWDepth; }

    [DllImport("virtdisk.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int OpenVirtualDisk(ref StorageType type, string path, uint access, uint flags,
        ref OpenParameters parameters, out SafeFileHandle handle);

    [DllImport("virtdisk.dll", ExactSpelling = true)]
    private static extern int CompactVirtualDisk(SafeFileHandle handle, uint flags, IntPtr parameters, IntPtr overlapped);

    internal static int CompactOffline(string path)
    {
        var vhdx = new StorageType { Device = 3, Vendor = new("ec984aec-a0f9-47e9-901f-71415a66345b") };
        var parameters = new OpenParameters { Version = 1, RWDepth = 1 };
        const uint metaOps = 0x00200000;
        int error = OpenVirtualDisk(ref vhdx, path, metaOps, 0, ref parameters, out var handle);
        using (handle)
            return error != 0 ? error : CompactVirtualDisk(handle, 0, IntPtr.Zero, IntPtr.Zero);
    }
}

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace WslCompact;

internal static class Compaction
{
    public static async Task<(long Before, long After, bool TrimMissing)> Start(Distribution selected, bool trim, Action<string> status)
    {
        var disk = await Inventory.Check(selected.Id, selected.Identity);
        if (disk.Running != selected.Running) throw new IOException("실행 상태가 변경되었습니다. 다시 확인하세요.");
        var before = disk.Size!.Value;
        bool missing = false;
        if (disk.Running || trim)
        {
            if (trim)
            {
                if (!disk.Running) status($"{disk.Name} 시작 및 빈 블록 정리 준비 중");
                var tool = await Inventory.Linux(disk, 60, "/bin/sh", "-c", FindTrim);
                if (tool == "missing")
                {
                    missing = true;
                    status("fstrim을 찾지 못해 빈 블록 정리를 건너뜁니다.");
                }
                else
                {
                    if (!TrimPaths.Contains(tool)) throw new IOException("fstrim 경로를 확인할 수 없습니다.");
                    status($"Linux에서 빈 블록 정리 중 ({tool})");
                    await Inventory.Linux(disk, 600, tool, "/");
                    status("빈 블록 정리 완료");
                }
            }
            status("파일 시스템 동기화 중");
            await Inventory.Linux(disk, 120, "sync");
            disk = await Inventory.Check(disk.Id, disk.Identity);
            if (disk.Running)
            {
                status($"{disk.Name} 종료 중");
                await Inventory.Run(60, "--terminate", disk.Name);
            }
        }
        status("가상 디스크 연결 해제 확인 중");
        // Allow the WSL VM to go idle. Probe the file only until Windows releases it.
        if (!await WaitForRelease(disk.Disk!, TimeSpan.FromSeconds(120), status))
        {
            var running = (await Inventory.Read()).Where(x => x.Running).Select(x => x.Name).ToArray();
            throw new IOException(running.Length > 0
                ? $"디스크 잠금이 120초 동안 유지됐습니다. 실행 중인 배포판({string.Join(", ", running)})과 WSL 연결 프로그램을 확인하세요."
                : "모든 배포판이 중지됐지만 디스크 잠금이 120초 동안 유지됐습니다. Docker Desktop과 WSL 연결 프로그램을 확인하고 다시 시도하세요.");
        }
        disk = await Inventory.Check(disk.Id, disk.Identity);
        if (disk.Running || !Offline(disk.Disk!))
            throw new IOException("배포판이 다시 시작됐거나 디스크가 사용 중입니다. 자동 연결 프로그램을 닫고 다시 시도하세요.");

        status("VHDX 압축 중 · 완료될 때까지 WSL을 시작하지 마세요");
        int code = await Task.Run(() => CompactOffline(disk.Disk!));
        if (code is 5 or 1314)
        {
            status("디스크 접근을 위한 관리자 권한 요청 중");
            code = await Elevated(disk, status);
        }
        if (code == RecheckFailed) throw new IOException("관리자 계정, 배포판 등록 정보 또는 디스크 잠금 상태를 확인하세요.");
        if (code != 0) throw new Win32Exception(code, $"압축 실패 (0x{code:X8}) · {new Win32Exception(code).Message}");
        return (before, new FileInfo(disk.Disk!).Length, missing);
    }

    internal static readonly string[] TrimPaths = ["/usr/sbin/fstrim", "/sbin/fstrim", "/usr/bin/fstrim", "/bin/fstrim"];
    internal static readonly string FindTrim =
        "for p in " + string.Join(" ", TrimPaths) + "; do if [ -x \"$p\" ]; then echo \"$p\"; exit 0; fi; done; echo missing";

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
                status($"Windows에서 디스크 잠금 해제 대기 중 · {elapsed}초 / {(int)limit.TotalSeconds}초");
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
        using var worker = await Task.Run(() => Process.Start(start)) ?? throw new IOException("압축 프로세스 실행 실패");
        status("VHDX 압축 중 · 완료될 때까지 WSL을 시작하지 마세요");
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

using WslCompact;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

static void Assert(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}
Assert(Inventory.ParseUsage("Filesystem 1024-blocks Used Available Capacity Mounted on\n/dev/sdc 400 128 256 33% /") == 131072, "df units");
Assert(Inventory.ParseUsage("X\n/dev/disk with spaces 200 123 77 61% /\r\n") == 123*1024, "device name");
try { Inventory.ParseUsage("warning"); throw new Exception("Bad df accepted"); } catch (IOException) { Console.WriteLine("PASS bad df"); }
Assert(Inventory.DiskPath(@"\\?\C:\WSL",null) == @"C:\WSL\ext4.vhdx", "default VHDX");
Assert(Inventory.DiskPath(@"D:\Linux","root disk.vhdx") == @"D:\Linux\root disk.vhdx", "custom VHDX");
Assert(Inventory.DiskPath(@"D:\Linux",@"..\other.vhdx") == null, "reject traversal");
Assert(Inventory.DiskPath(@"\\host\folder","test.vhdx") == null, "reject network path");
Assert(Inventory.ListsCompact("--manage <Distro> <Options...>\r\n        --compact\r\n            WSL 2 배포의 VHDX 파일을 압축합니다."), "detect built-in compaction");
Assert(!Inventory.ListsCompact("--manage <Distro> <Options...>\n  --set-sparse, -s <true|false>\n  --compacted"), "older WSL without compaction");
var disk = new Distribution(Guid.NewGuid(),"Demo",2,@"C:\example.vhdx",true);
Assert((disk with { Disk=@"C:\changed.vhdx" }).Identity != disk.Identity, "path revalidation");
Assert((disk with { Running=false }).Identity == disk.Identity, "stable while stopping");
Assert((disk with { Version=1 }).BlockReason!=null, "reject WSL 1");
Assert(await Compaction.Worker(["--compact","bad-input","x"]) !=0, "reject invalid worker call");

Assert(Compaction.TrimPaths[0] == "/usr/sbin/fstrim", "Ubuntu fstrim absolute path");

var temp = Path.Combine(Path.GetTempPath(), $"WslCompact-Test-{Guid.NewGuid():N}.vhdx");
File.WriteAllBytes(temp, []);
try
{
    var local = disk with { Disk=temp };
    Assert(local.BlockReason == null, "accept regular file");
    using (var fsutil = Process.Start("fsutil", ["sparse", "setflag", temp])) fsutil.WaitForExit();
    Assert((File.GetAttributes(temp) & FileAttributes.SparseFile) != 0, "test file is sparse");
    Assert(local.BlockReason?.Contains("wsl --terminate Demo, wait about a minute, then run: wsl --manage Demo --set-sparse false") == true, "reject sparse file");
    DenyWrite(temp);
    Assert(await Compaction.WaitForRelease(temp, TimeSpan.Zero, Console.WriteLine), "access denied is not a lock");
}
finally { File.Delete(temp); }
if (args.Contains("--lock-test"))
{
    string test = Path.GetTempFileName();
    try
    {
        using (var held = File.Open(test, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert(!await Compaction.WaitForRelease(test, TimeSpan.FromSeconds(1), Console.WriteLine), "timeout when still locked");
            var wait = Compaction.WaitForRelease(test, TimeSpan.FromSeconds(120), Console.WriteLine);
            await Task.Delay(TimeSpan.FromSeconds(65));
            Assert(!wait.IsCompleted, "still waiting at 65 seconds");
            held.Dispose();
            Assert(await wait, "continue on delayed release");
        }
    }
    finally { File.Delete(test); }
    try { await Compaction.WaitForRelease(test, TimeSpan.Zero, Console.WriteLine); throw new Exception("Missing file treated as locked"); }
    catch (FileNotFoundException) { Console.WriteLine("PASS missing file distinguished from lock"); }
}

if (args.Contains("--sandbox-vhdx"))
{
    // Build a fresh, unmounted, disposable VHDX. No WSL calls and no existing files are accepted.
    var path = Path.Combine(Path.GetTempPath(), $"WslCompact-Test-{Guid.NewGuid():N}.vhdx");
    var storage = new Storage { Device=3, Vendor=new("ec984aec-a0f9-47e9-901f-71415a66345b") };
    var param = new Parameters { Version=2, MaximumSize=268435456 };
    int error = CreateVirtualDisk(ref storage,path,0,0,0,0,ref param,0,out var handle);
    handle.Dispose();
    Assert(error==0, $"CreateVirtualDisk (0x{error:X8})");
    try
    {
        error = Compaction.CompactOffline(path);
        Assert(error==0, $"CompactVirtualDisk (0x{error:X8})");
        DenyWrite(path);
        error = Compaction.CompactOffline(path);
        Assert(error==5, $"access denied requests elevation (0x{error:X8})");
    }
    finally { File.Delete(path); }
}

static void DenyWrite(string path)
{
    var file = new FileInfo(path);
    var acl = file.GetAccessControl();
    acl.AddAccessRule(new(WindowsIdentity.GetCurrent().User!, FileSystemRights.WriteData, AccessControlType.Deny));
    file.SetAccessControl(acl);
}

[DllImport("virtdisk.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
static extern int CreateVirtualDisk(ref Storage storage, string path, uint access, nint attr, uint flags,
    uint providerFlags,ref Parameters parameters,nint overlapped,out SafeFileHandle handle);
[StructLayout(LayoutKind.Sequential)]
struct Storage { public uint Device; public Guid Vendor; }
[StructLayout(LayoutKind.Explicit,Size=256)]
struct Parameters
{
    [FieldOffset(0)] public uint Version;
    [FieldOffset(24)] public ulong MaximumSize;
}

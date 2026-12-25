# WSL Compact

A WinUI 3 desktop app that reclaims space from WSL 2 virtual disks on Windows. It detects distributions registered to your Windows account and lets you compact one disk at a time.

[Download WslCompact.exe for Windows x64](https://github.com/cong16-oss/WSL-Compact/releases/latest/download/WslCompact.exe) · [Release notes](https://github.com/cong16-oss/WSL-Compact/releases)

The unsigned single-file executable includes .NET and the Windows App SDK. It extracts runtime files on first launch.

## Compact a disk

1. Select a distribution. Hover over the disk path to verify the full location.
2. Select **Analyze** to read Linux disk usage. For a stopped distribution, the app asks before starting it. It may remain running after analysis.
3. **Back up important data and save your work.** Close any editors or tools that automatically reconnect to WSL.
4. Select **Compact disk** and review the confirmation. If the distribution is running, the app runs `sync` and stops all its processes with `wsl --terminate`. A stopped distribution stays stopped unless you enable trimming.
5. Keep your PC on and leave the distribution stopped until the result appears. Check **Activity log** for progress. The app does not restart the distribution after compaction.

## What to expect

- **Estimated savings** subtracts Linux root file system usage from the VHDX file length. Metadata, block layout and sparse allocation can affect the result. Actual savings can be zero.
- **Trimming** runs `fstrim /` before shutdown. If the tool is missing, the app skips it and reports a warning. If the tool returns an error, the operation stops.
- **Disk locks** can persist after a distribution stops. The app waits up to 120 seconds for Windows to release the file. If it stays locked, check Docker Desktop and other WSL clients. The app never runs `wsl --shutdown`.
- **Administrator access** is requested only if Windows denies the initial compaction attempt. Use the same Windows account. Canceling the prompt leaves the distribution stopped.
- **Compatibility** requires a local WSL 2 VHDX and the Windows [CompactVirtualDisk API](https://learn.microsoft.com/en-us/windows/win32/api/virtdisk/nf-virtdisk-compactvirtualdisk). WSL 1 and read-only, linked, compressed or encrypted disk files are unsupported. Windows also rejects sparse disks. Turn sparse mode off with `wsl --manage <name> --set-sparse false` before compacting.
- The activity log lasts for the current session. Windows and WSL may return errors in your system language.

## Build and test

Run these commands in PowerShell on Windows x64 with the .NET 10 SDK and access to NuGet.

```powershell
dotnet publish .\WslCompact.csproj -c Release -o .\Release
dotnet run --project .\Tests\Tests.csproj
dotnet run --project .\Tests\Tests.csproj -- --sandbox-vhdx --lock-test
```

The optional integration tests hold a temporary file lock for 65 seconds and compact a newly created, empty VHDX. They leave registered WSL distributions untouched.

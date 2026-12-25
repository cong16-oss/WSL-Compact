# WSL Compact

A WinUI 3 desktop app that reclaims space from WSL 2 virtual disks on Windows. It detects distributions registered to your Windows account and lets you compact one disk at a time.

## Download

Both versions run on Windows x64 and include .NET and the Windows App SDK. They are unsigned, so Windows SmartScreen may show a warning.

- **[Installer](https://github.com/cong16-oss/WSL-Compact/releases/latest/download/WslCompactSetup.exe)** adds the app to Program Files and the Start menu. It asks for administrator access. Remove the app from Windows Settings at any time. Your WSL distributions stay untouched.
- **[Portable](https://github.com/cong16-oss/WSL-Compact/releases/latest/download/WslCompact.exe)** is a single file that needs no installation. It extracts runtime files to your temporary folder on first launch. The installer is the safer choice, because other programs cannot change files in Program Files without administrator access.

See the [release notes](https://github.com/cong16-oss/WSL-Compact/releases) for changes. Close the app before you upgrade or remove it.

## Compact a disk

1. Select a distribution. Hover over the disk path to verify the full location.
2. Select **Analyze** to read Linux disk usage. For a stopped distribution, the app asks before starting it. It may remain running after analysis.
3. **Back up important data and save your work.** Close any editors or tools that automatically reconnect to WSL.
4. Select **Compact disk** and review the confirmation. If the distribution is running, the app runs `sync` and stops all its processes with `wsl --terminate`. A stopped distribution stays stopped with WSL 3.0 or later. With earlier versions, trimming starts it briefly and then stops it again. Clear the trim option to keep it stopped.
5. Keep your PC on and leave the distribution stopped until the result appears. Check **Activity log** for progress. The app does not restart the distribution after compaction.

## What to expect

- **Estimated savings** subtracts Linux root file system usage from the VHDX file length. Metadata, block layout and sparse allocation can affect the result. Actual savings can be zero.
- **WSL 3.0 or later** can trim and compact a disk itself. The app detects this and runs `wsl --manage <name> --compact`, which usually finishes much sooner. It asks before stopping a running distribution, which the command alone does not do. If the command fails, the app tries the direct method that it uses with earlier versions.
- **Trimming** applies to earlier WSL versions. The app runs `fstrim /` before shutdown by default. Depending on your WSL version and mount options, the file may barely shrink without it. If the tool is missing, the app skips it and reports a warning. If the tool returns an error, the operation stops.
- **Disk locks** can persist after a distribution stops. The direct method waits up to 120 seconds for Windows to release the file. If it stays locked, check Docker Desktop and other WSL clients. The app never runs `wsl --shutdown`.
- **Administrator access** is requested only if Windows denies the direct method access to the disk. Use the same Windows account. Canceling the prompt leaves the distribution stopped.
- **Compatibility** requires a local WSL 2 VHDX and the Windows [CompactVirtualDisk API](https://learn.microsoft.com/en-us/windows/win32/api/virtdisk/nf-virtdisk-compactvirtualdisk). WSL 1 and read-only, linked, compressed or encrypted disk files are unsupported. Windows also rejects sparse disks. Stop the distribution with `wsl --terminate <name>`, wait about a minute for Windows to release the disk, then turn sparse mode off with `wsl --manage <name> --set-sparse false`.
- The activity log lasts for the current session. Windows and WSL may return errors in your system language.

## Build and test

Run these commands in PowerShell on Windows x64 with the .NET 10 SDK and access to NuGet.

```powershell
dotnet publish .\WslCompact.csproj -c Release -o .\Release
dotnet run --project .\Tests\Tests.csproj
dotnet run --project .\Tests\Tests.csproj -- --sandbox-vhdx --lock-test
```

The optional integration tests hold a temporary file lock for 65 seconds and compact a newly created, empty VHDX. They leave registered WSL distributions untouched.

To build the installer, install [Inno Setup 6](https://jrsoftware.org/isinfo.php) and run these commands. The result is `Release\WslCompactSetup.exe`.

```powershell
dotnet publish .\WslCompact.csproj -c Release -p:PublishSingleFile=false -o .\Release\app
& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" .\Installer\WslCompact.iss
```

## License

WSL Compact is available under the [Apache License 2.0](LICENSE). The executables also include .NET, the Windows App SDK and other Microsoft components, which remain under [their own terms](Licenses/README.txt).

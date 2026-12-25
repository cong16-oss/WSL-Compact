# WSL Compact

Windows에서 현재 사용자에게 등록된 WSL 배포판을 찾고, 선택한 WSL 2 배포판의 VHDX 파일을 압축하는 한국어 WinUI 3 앱입니다.

## 실행

[최신 릴리스](https://github.com/cong16-oss/WSL-Compact/releases/latest)에서 `WslCompact.exe`를 내려받아 Windows x64에서 실행하세요. .NET과 Windows App SDK 런타임을 포함합니다. 첫 실행 시 임시 폴더에 실행 구성 요소를 풀 수 있습니다.

1. 왼쪽 목록에서 배포판을 선택하고 이름과 경로를 확인합니다. 경로 위에 마우스를 올리면 전체 경로가 표시됩니다.
2. 실행 중인 배포판은 선택 시 루트 파일 시스템의 사용량을 읽습니다. 중지된 배포판은 **사용량 분석**을 누르고 시작에 동의해야 Linux 사용량을 읽습니다. 분석 후에도 실행 상태로 남을 수 있습니다.
3. 중요한 데이터를 백업하고 실행 중인 작업을 저장하세요. VS Code 등 배포판에 자동으로 다시 연결하는 앱도 닫아 주세요.
4. **디스크 압축**을 누르고 확인창에서 진행 여부를 선택합니다. 취소가 기본입니다. 실행 중인 배포판은 선택적으로 `fstrim /`을 실행한 다음 `sync`와 `wsl --terminate`로 해당 배포판의 프로세스를 종료합니다. 중지된 배포판은 기본적으로 바로 압축합니다. 중지 상태에서 빈 블록 정리를 선택하면 해당 배포판만 일시적으로 시작한 뒤 종료합니다.
5. 압축 중에는 해당 배포판을 시작하거나 PC를 끄지 마세요. 완료되면 파일 크기 변화를 확인합니다. 앱이 배포판을 다시 시작하지는 않습니다.

## 표시값과 제한

- 가상 디스크 파일 크기는 Windows에서 읽은 VHDX 파일 길이입니다. 희소 파일의 경우 NTFS에서 실제 할당된 공간과 다를 수 있습니다.
- 예상 회수량은 파일 길이에서 Linux의 `df -kP /` 사용량을 뺀 값입니다. 파일 시스템 메타데이터와 블록 배치 등에 따라 실제 회수량과 차이가 있을 수 있으며, 결과가 0일 수도 있습니다.
- 압축은 Windows의 [CompactVirtualDisk](https://learn.microsoft.com/en-us/windows/win32/api/virtdisk/nf-virtdisk-compactvirtualdisk) API로 수행합니다. `/usr/sbin/fstrim` 등 표준 경로에서 실행 파일을 찾습니다. 도구가 없으면 경고를 남기고 빈 블록 정리를 생략합니다. 도구 자체가 오류를 반환하면 압축 전에 중단합니다.
- 배포판 종료 후 Windows의 디스크 잠금 해제까지 최대 120초 동안 기다립니다. WSL 전체 종료를 요청하지 않습니다. 잠금이 풀리지 않으면 WSL에 자동 연결되는 프로그램을 확인하세요.
- Windows가 압축 권한을 거부하면 관리자 권한을 요청합니다. 같은 Windows 계정에서 승인하세요. 이 단계에서 취소하면 이미 종료된 배포판은 중지된 상태로 남습니다.
- 로컬 드라이브의 일반 VHDX 파일을 대상으로 합니다. WSL 1, 읽기 전용, 압축, 암호화, 링크 파일은 지원하지 않습니다. 사용 중인 파일은 작업을 중단합니다.
- 작업 기록은 현재 실행 세션에만 보관합니다. 압축 중에는 단계별 상태를 표시합니다.

## 개발 및 테스트

Windows x64, .NET 10 SDK와 NuGet 연결이 필요합니다. 프로젝트 폴더의 PowerShell에서 다음 명령을 실행합니다.

```powershell
dotnet publish .\WslCompact.csproj -c Release -o .\Release
dotnet run --project .\Tests\Tests.csproj
dotnet run --project .\Tests\Tests.csproj -- --sandbox-vhdx --lock-test
```

마지막 명령은 임시 파일을 65초 동안 잠가 대기 동작을 검사하고 새 빈 VHDX로 압축 API를 확인합니다. 테스트가 만든 임시 파일만 삭제하며 실제 WSL 배포판을 조작하지 않습니다.

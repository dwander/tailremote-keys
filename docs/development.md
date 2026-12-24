# 개발 안내

TailRemote 웹 뷰어로 맥을 조작할 때 쓰는 윈도우 트레이 앱입니다. TailRemote 자체는 수정하지 않습니다.

왜 이렇게 만들었는지와 겪은 문제는 [findings.md](findings.md)에 있습니다.

## 기능

| 누른 키 | 맥에 전달되는 키 |
|---|---|
| Win | Option |
| 왼쪽 Alt | Command |
| 한/영(우측 Alt) | F18, 또는 트레이 메뉴에서 오른쪽 Option |

| 단축키 | 동작 |
|---|---|
| `Ctrl+Alt+F12` | 키 변환 켜기/끄기 |
| `Ctrl+Alt+F11` | 원격 창을 맥 해상도에 맞추기 |

키 변환은 원격 창에 포커스가 있을 때만 동작합니다. 창 맞춤은 원격 창이 새로 열리거나 맥 해상도가 바뀌면 자동으로 실행됩니다.

## 사용 전 설정

- TailRemote 뷰어의 "Ctrl / Cmd 바꾸기"는 끕니다. 켜면 키가 두 번 바뀝니다.
- 뷰어의 보기 설정은 1:1, 브라우저 확대 비율은 100%로 둡니다.
- 맥의 "이전 입력 소스 선택" 단축키를 F18로 지정합니다.

## 빌드와 실행

.NET 10 SDK가 필요합니다. 실행하는 PC에는 .NET 10 Desktop Runtime이 있어야 합니다.

```powershell
dotnet publish -c Release -o publish --self-contained false
.\publish\TailRemoteKeys.exe
```

앱이 켜져 있으면 `publish`의 파일이 잠겨 빌드가 실패합니다. 먼저 트레이 메뉴에서 종료하세요.

## 구조

| 파일 | 역할 |
|---|---|
| `Program.cs` | 트레이 메뉴, 설정 저장 |
| `KeyRemapper.cs` | 키보드 훅, 변환 규칙, 눌린 키 추적 |
| `KeySender.cs` | 원격 창에 키 메시지를 순서대로 전송 |
| `ViewerWindow.cs` | 원격 창과 페이지 영역 찾기 |
| `HostStatus.cs` | 맥 주소 찾기, 해상도 읽기 |
| `WindowFitter.cs` | 창 크기 계산과 조절 |
| `Native.cs` | Win32 선언 |
| `assets/make_icons.py` | 아이콘 생성(Pillow 필요) |

스레드는 세 개입니다.

- **UI 스레드:** 트레이와 키보드 훅을 처리합니다. 훅이 늦어지면 PC 전체의 키 입력이 느려지므로 여기서 네트워크나 대기 작업을 하면 안 됩니다.
- **KeySender:** 키 전송을 맡습니다.
- **WindowFitter:** 네트워크 요청과 창 조절을 맡습니다.

## 설정 저장 위치

모두 `HKEY_CURRENT_USER` 아래에 있습니다.

| 위치 | 내용 |
|---|---|
| `Software\TailRemoteKeys` → `HangulAsF18` | 1이면 F18, 0이면 오른쪽 Option |
| `Software\TailRemoteKeys` → `AutoFit` | 1이면 창 자동 맞춤 |
| `Software\TailRemoteKeys\Hosts` | 맥 이름별 접속 주소 |
| `Software\Microsoft\Windows\CurrentVersion\Run` → `TailRemoteKeys` | 자동 실행 경로 |

값이 없으면 F18과 자동 맞춤이 기본입니다. 저장된 맥 주소로 연결되지 않으면 Tailscale에서 다시 찾습니다.

## 테스트

Python 3, Chrome이 필요합니다. 창 맞춤 테스트는 TailRemote 저장소의 `web` 폴더도 사용합니다. 이 저장소 옆에 `tailremote`가 없으면 `TAILREMOTE_WEB`으로 위치를 지정하세요.

```powershell
dotnet publish -c Release -o testbuild --self-contained false
python tests/test_keys.py
python tests/test_fit.py
```

- 임시 Chrome 창을 띄워 시험하며, 합쳐서 40초쯤 걸립니다. **그동안 키보드와 마우스를 쓰지 마세요.**
- 두 테스트가 화면 포커스를 함께 쓰므로 동시에 실행하면 안 됩니다.
- `ABORTED`가 나오면 다른 창이 포커스를 쥐고 있어 시험을 시작하지 못한 것입니다. 다시 실행하세요.
- 설치해 쓰는 앱은 켜 둔 채로 실행해도 됩니다.
- `python tests/test_keys.py --stress`는 빠른 연속 입력을 25초 동안 추가로 반복합니다.
- Chrome이 다른 위치에 있으면 `CHROME`으로 경로를 지정하세요.

가상 입력을 쓰는 테스트이므로, 키 변환을 고쳤다면 실제 키보드와 맥으로도 확인해야 합니다.

- [ ] 한/영 키로 맥의 입력 언어가 바뀐다
- [ ] `Alt+C`, `Alt+V`로 두 컴퓨터 사이에 복사와 붙여넣기가 된다
- [ ] `Alt+Tab`이 맥의 앱 전환으로 동작한다
- [ ] Alt를 누른 채 다른 창에 다녀와도 Command가 눌린 채 남지 않는다

<img src="assets/icon.png" width="96" alt="TailRemote Keys 아이콘">

# TailRemote Keys

윈도우에서 [TailRemote](https://github.com/LewisOrton/tailremote) 웹 뷰어로 맥을 조작할 때, 키보드를 맥 배열에 맞추고 원격 창을 맥 해상도에 맞춰 주는 트레이 앱입니다.

TailRemote와 별개로 만든 앱이며, TailRemote를 수정하지 않습니다.

## 키 변환

원격 창에 포커스가 있을 때만 동작합니다.

| 누른 키 | 맥에 전달되는 키 |
|---|---|
| Win | Option |
| 왼쪽 Alt | Command |
| 한/영(우측 Alt) | F18 (트레이 메뉴에서 오른쪽 Option으로 변경 가능) |

`Alt+Tab`, `Alt+V` 같은 조합도 윈도우가 가로채지 않고 맥의 Cmd 단축키로 전달됩니다.

## 창 크기 맞춤

원격 창의 화면 영역을 맥 해상도와 똑같이 맞춰, 1:1 보기에서 여백과 스크롤바가 생기지 않게 합니다. 원격 창이 새로 열리거나 맥 해상도가 바뀌면 자동으로 맞추며, 직접 조절한 크기는 그대로 둡니다.

## 단축키

| 단축키 | 동작 |
|---|---|
| `Ctrl+Alt+F12` | 키 변환 켜기/끄기 |
| `Ctrl+Alt+F11` | 원격 창 크기 바로 맞추기 |

키 변환을 켠 동안에는 `Alt+Tab`도 맥으로 전달됩니다. 윈도우로 나오려면 `Ctrl+Alt+F12`를 누르거나 작업 표시줄을 클릭하세요.

## 필요한 것

- Windows 11, Chrome (Edge, Brave, Whale도 인식하지만 시험하지 않았습니다)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (빌드할 때)
- 맥에서 실행 중인 TailRemote
- 창 크기 맞춤에는 Tailscale 연결 (LAN / VPN 모드는 지원하지 않습니다)

## 설치

```powershell
git clone https://github.com/dwander/tailremote-keys.git
cd tailremote-keys
dotnet publish -c Release -o publish --self-contained false
.\publish\TailRemoteKeys.exe
```

트레이에 파란색 ⌘ 아이콘이 나타나면 실행된 것입니다. 키 변환을 끄면 회색으로 바뀝니다. 계속 쓰려면 트레이 메뉴에서 "Windows 시작 시 실행"을 켜세요.

### 처음 한 번 설정할 것

1. **맥:** 시스템 설정의 키보드 단축키에서 "이전 입력 소스 선택"을 F18로 지정합니다.
2. **TailRemote 뷰어:** "Ctrl / Cmd 바꾸기"를 끄고, 보기를 1:1로 설정합니다.
3. **브라우저:** 확대 비율을 100%로 둡니다. 원격 화면은 일반 탭보다 앱으로 설치한 창에서 여는 것을 권장합니다.

## 문제가 생기면

| 증상 | 확인할 것 |
|---|---|
| 키가 바뀌지 않음 | 트레이 아이콘이 회색이면 `Ctrl+Alt+F12`로 켭니다. |
| 한/영 전환이 안 됨 | 맥의 "이전 입력 소스 선택" 단축키가 F18인지 확인합니다. |
| 창 크기가 맞지 않음 | `Ctrl+Alt+F11`을 누르고, 알림이 나오면 그 이유를 확인합니다. |
| 스크롤바가 남음 | `Ctrl+Alt+F11`로 다시 맞춥니다. |
| `Win+L`을 누르면 PC가 잠김 | 윈도우가 직접 처리하는 키라 막을 수 없습니다. |

그 밖의 제한은 [알려진 제한](docs/findings.md#알려진-제한)에 있습니다.

## 문서

- [개발 안내](docs/development.md): 구조, 설정 저장 위치, 테스트
- [만들면서 알게 된 것](docs/findings.md): 동작 원리, 겪은 문제와 해결, TailRemote 업데이트 후 확인할 것

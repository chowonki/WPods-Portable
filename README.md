<p align="center"><img src="docs/logo.png" width="104" alt="WPods"></p>

<h1 align="center">WPods Portable</h1>

<p align="center">Windows 10·11 x64에서 AirPods을 연결하고, 배터리와 마이크를 확인하는 비공식 포터블판입니다.</p>

<p align="center">
  <a href="https://github.com/chowonki/WPods-Portable/releases/download/0.4.5-portable.3/WPods-0.4.5-portable.3-win-x64.zip"><strong>Windows x64 ZIP 다운로드</strong></a> ·
  <a href="https://github.com/chowonki/WPods-Portable/releases/tag/0.4.5-portable.3">릴리스와 체크섬</a> ·
  <a href="docs/PORTABLE-KO.txt">사용 안내</a> ·
  <a href="PORTABLE.md">English / Build</a>
</p>

> **원본은 [fpndev (rimjoeh)](https://github.com/FPNDev)와 [기여자들](https://github.com/FPNDev/wpods/graphs/contributors)이 개발한 [FPNDev/wpods](https://github.com/FPNDev/wpods)입니다.** 이 저장소는 [원본 커밋 30dc36d](https://github.com/FPNDev/wpods/commit/30dc36db1c45aa4dbdfea1dbe67354eba6bac6ef)을 바탕으로 [chowonki](https://github.com/chowonki)가 2026년 12월 13일에 공개한 포크입니다. 원본의 설명과 크레딧은 [원본 README](README.upstream.md)에 보존했습니다.

## 시작하기

1. ZIP 전체를 쓰기 가능한 폴더에 풉니다. 설치판 WPods이 실행 중이면 트레이에서 종료합니다.
2. **드라이버 설치 없이 사용하려면** 첫 실행 전에 빈 파일 `Data\standalone.flag`를 만들거나 `WPods.exe --standalone`으로 실행합니다.
3. 전체 기능을 사용하려면 `WPods.exe`를 실행합니다. 누락된 구성 요소를 설치한 뒤 Windows를 직접 다시 시작하고 앱을 엽니다.

> [!IMPORTANT]
> 일반 실행 시 USBip 드라이버가 없으면 [usbip-win2 0.9.8.1](https://github.com/vadimgrn/usbip-win2/releases/tag/v.0.9.8.1) 설치 파일을 다운로드하고 크기와 SHA-256을 확인합니다. WPods 서비스가 없으면 동봉한 지원 패키지도 검증한 뒤 설치합니다. 관리자 승인이 최대 두 번 필요할 수 있습니다. 설치 중 USB 및 Bluetooth 연결이 잠시 끊길 수 있습니다.
>
> **드라이버와 서비스는 PC에 남습니다.** 제거하려면 Windows의 설치된 앱에서 WPods Portable Support를 먼저 제거하세요. USBip는 다른 프로그램에서 사용하지 않는 경우에만 제거하세요.

| 항목 | 용도 |
| --- | --- |
| `WPods.exe` | 앱 실행 |
| `App/` | 화면, 언어, 오디오 코덱, 소음 억제 모델, 지원 서비스 설치 패키지 |
| `Data/` | 사용자 설정, 로그, WebView2 프로필, 다운로드 캐시 |

Windows 10 버전 2004 이상 또는 Windows 11 x64와 Microsoft Edge WebView2 런타임이 필요합니다. .NET 10 런타임은 포함되어 있습니다. 포터블 실행 파일과 지원 서비스 MSI는 미서명입니다.

## 포터블판에서 바뀐 점

- **기본 모드**에서 Windows Bluetooth 연결과 재연결, 오디오 믹서, 저지연 유지, 단축키, 배터리 알림을 사용할 수 있습니다. 주변 배터리는 모델별로 가장 강한 신호를 바탕으로 한 10% 단위의 추정치입니다.
- **전체 모드**에서 호환 서비스와 장치가 있으면 원본의 소음 제어, 착용 감지, 마이크 모드 등을 사용할 수 있습니다. 지원 기능은 AirPods 모델과 Bluetooth 어댑터에 따라 달라집니다.
- **마이크 테스트**에서 입력 장치를 선택하고 최대 10초 동안 녹음할 수 있습니다. 실시간 레벨과 최댓값을 보고 Windows 기본 출력 장치로 다시 들을 수 있습니다. 녹음은 메모리에만 보관하며 화면을 나가거나 창을 최소화하면 삭제됩니다.
- 케이스를 열 때 알림이 반복되는 현상과 대화 인지 기능이 다른 출력 장치의 음량까지 낮추는 문제를 수정했습니다. 관련 원본 이슈는 [#61](https://github.com/FPNDev/wpods/issues/61)과 [#57](https://github.com/FPNDev/wpods/issues/57)입니다.

## 빌드와 검증

개발 환경과 테스트 명령은 [빌드 문서](PORTABLE.md#build)에 정리했습니다. Windows x64 환경에서 PowerShell 7로 다음 명령을 실행합니다.

~~~powershell
./build-portable.ps1
~~~

배포본은 설치 로직, 주변 기기, 마이크 테스트에 대한 자동 검사 143개를 통과했습니다. Windows에서 앱 실행과 입력 장치 목록을 확인했고, 합성 입력과 무음 출력으로 녹음·재생 흐름을 점검했습니다. 실제 드라이버 설치와 AirPods 실기기 녹음은 검증하지 않았습니다.

## 출처와 라이선스

- WPods 원본 코드 및 인터페이스 © 2026 fpndev (rimjoeh). 원본과 이 포크는 [GNU GPL v3](LICENSE)를 따릅니다.
- 코덱과 모델은 [원본 WPods v0.4.5](https://github.com/FPNDev/wpods/releases/tag/v0.4.5) 배포본에서 가져옵니다. 개별 구성 요소의 원작자와 라이선스는 [제3자 고지문](THIRD-PARTY-NOTICES.txt)을 참조하세요.
- Apple 및 AirPods는 Apple Inc.의 상표입니다. 이 프로젝트는 Apple과 제휴하지 않은 독립 프로젝트입니다.

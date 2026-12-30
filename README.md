# StickyMemo

바탕 화면에 띄워 두는 Windows용 스티커 메모 앱입니다. 글뿐 아니라 작업 항목, 일정표, 이미지, 그림을 메모 하나에 함께 담을 수 있습니다.

<p align="center">
  <img src="StickyMemo/Guide/images/overview.png" width="300" alt="작업 항목과 일정표가 있는 메모">
  <img src="StickyMemo/Guide/images/list.png" width="300" alt="메모 목록">
</p>

## 주요 기능

- **작업 항목**: 번호가 자동으로 붙고, 끌어서 순서를 바꿉니다.
- **일정표**: 연도별로 나뉘고 날짜순으로 자동 정렬됩니다. 해를 넘기는 연속 일정도 넣을 수 있습니다.
- **이미지와 그림**: 이미지 추가, 화면 캡처, 직접 그리기를 지원하고 크기와 위치를 바꿀 수 있습니다.
- **글 서식**: 굵게, 기울임꼴, 밑줄, 취소선, 글머리 기호
- **자리를 덜 차지하는 화면**: 다른 창을 보는 동안에는 기능바가 숨고 메모가 짧아집니다.
- **여섯 가지 색과 어두운 테마**
- **자동 저장**: 메모는 이 PC에만 저장되며 계정이 필요 없습니다. 동기화 기능은 없습니다.

## 설치와 실행

64비트 Windows 10 또는 Windows 11이 필요합니다. 배포용 zip에는 필요한 것이 모두 들어 있어 .NET을 따로 설치하지 않아도 됩니다.

1. [Releases](https://github.com/kalose1017/StickyMemo/releases)에서 `StickyMemo_1.0.zip`을 받습니다.
2. 압축을 풀고 폴더를 계속 둘 곳으로 옮깁니다. 압축 파일 안에서 바로 실행하지 마세요.
3. `StickyMemo.exe`를 실행합니다.

> **"Windows의 PC 보호" 창이 나오면**
> 게시자 서명이 없는 프로그램이라 나오는 안내입니다. 이 저장소에서 받은 파일이 맞다면 `추가 정보` → `실행`을 누르세요.

처음 실행하면 **Windows 시작 시 자동 실행**이 켜집니다. 메모 목록의 설정에서 끌 수 있습니다.

## 사용 가이드

### 기본 사용법

- 메모 위쪽의 단추는 왼쪽부터 색 바꾸기, 새 메모, 항상 위에 표시, 메뉴, 닫기입니다.
- 제목 줄의 빈 곳을 끌면 메모가 움직이고, 가장자리를 끌면 크기가 바뀝니다.
- `×`는 메모 창만 닫습니다. 메모 목록에서 다시 열 수 있습니다. **삭제한 메모는 되살릴 수 없습니다.**
- 프로그램을 끝내려면 메모 목록의 설정에서 `앱 종료 (열린 메모 유지)`를 누릅니다.

### 글 서식

<img src="StickyMemo/Guide/images/format.png" width="300" alt="서식을 넣은 메모">

글을 선택하고 아래쪽 기능바의 단추를 누릅니다. 글머리 기호를 뺀 서식은 작업 항목과 일정표의 글에도 쓸 수 있습니다. 웹 주소, 메일 주소, 전화번호는 `Ctrl`을 누른 채 클릭하면 열립니다.

### 작업 항목

<img src="StickyMemo/Guide/images/tasks.png" width="300" alt="작업 항목">

- 기능바의 `작업 항목 넣기`를 누르면 목록이 생깁니다.
- `+` 단추나 `Enter`로 항목을 추가합니다.
- 번호나 줄 오른쪽 끝의 손잡이를 끌어 순서를 바꿉니다.
- 줄의 `×`는 그 항목을, 제목 옆 휴지통은 목록 전체를 지웁니다.

### 일정표

<img src="StickyMemo/Guide/images/schedule.png" width="300" alt="연속 일정이 있는 일정표">

- 기능바의 `일정표 넣기`를 누르면 올해 칸이 생깁니다.
- `일정표` 제목 옆의 `+`는 연도를, 연도 옆의 `+`는 일정을 추가합니다.
- **연속 일정**: 시작 날짜를 고르고 줄 오른쪽의 `⇥`를 누르면 종료일을 고를 수 있습니다. 며칠간인지는 자동으로 계산됩니다.
- 해를 넘기는 일정은 다음 연도 칸이 있으면 그곳에도 점선 줄로 보입니다. 점선 줄을 누르면 원래 일정으로 갑니다.

작업 항목과 일정표는 제목 줄을 끌어 메모 안에서 통째로 옮길 수 있습니다.

### 이미지, 그리기, 화면 캡처

<p>
  <img src="StickyMemo/Guide/images/image.png" width="300" alt="이미지를 선택한 메모">
  <img src="StickyMemo/Guide/images/draw.png" width="400" alt="그리기 창">
</p>

- **이미지 넣기**: 기능바의 `이미지 추가`를 누르거나, 파일을 끌어다 놓거나, 복사한 이미지를 `Ctrl+V`로 붙여 넣습니다.
- **옮기기와 크기 조절**: 이미지를 끌어 옮기고, 클릭하면 나타나는 테두리의 점을 끌어 크기를 바꿉니다. 오른쪽 클릭하면 더 많은 메뉴가 나옵니다.
- **그리기**: 펜 색 10가지와 흰색, 검은색 배경을 고를 수 있습니다. `메모에 추가`를 누르면 메모에 들어갑니다.
- **화면 캡처**: 끌면 고른 영역이, 클릭하면 그 창 전체가 메모에 들어갑니다. `Esc`를 누르면 취소됩니다.

### 색과 테마

<p>
  <img src="StickyMemo/Guide/images/color-Ocean.png" width="220" alt="오션">
  <img src="StickyMemo/Guide/images/color-Lavender.png" width="220" alt="라벤더">
  <img src="StickyMemo/Guide/images/color-Mint.png" width="220" alt="민트">
  <img src="StickyMemo/Guide/images/color-Coral.png" width="220" alt="코랄">
  <img src="StickyMemo/Guide/images/color-Rose.png" width="220" alt="로즈">
  <img src="StickyMemo/Guide/images/color-Mono.png" width="220" alt="모노">
</p>

메모 왼쪽 위의 동그라미를 눌러 색을 고릅니다. 새 메모의 기본 색과 밝은 테마, 어두운 테마는 설정에서 바꿉니다.

### 메모 목록과 설정

<img src="StickyMemo/Guide/images/settings.png" width="300" alt="설정 화면">

- `Ctrl+H`를 누르거나 프로그램을 한 번 더 실행하면 메모 목록이 열립니다.
- 목록에서 메모를 클릭하면 화면 맨 앞으로 나옵니다. 닫은 메모도 다시 열립니다.
- 본문, 작업, 일정을 검색할 수 있습니다.
- 톱니바퀴를 누르면 설정이 열립니다.

### 단축키

| 기능 | 단축키 | 기능 | 단축키 |
|---|---|---|---|
| 새 메모 | `Ctrl+N` | 굵게 | `Ctrl+B` |
| 메모 목록 | `Ctrl+H` | 기울임꼴 | `Ctrl+I` |
| 메모 검색 | `Ctrl+F` | 밑줄 | `Ctrl+U` |
| 메모 닫기 | `Ctrl+W` | 취소선 | `Ctrl+T` |
| 메모 삭제 | `Ctrl+D` | 글머리 기호 | `Ctrl+Shift+L` |
| 다음 메모 | `Ctrl+Tab` | 화면 캡처 | `Ctrl+Shift+S` |
| 이전 메모 | `Ctrl+Shift+Tab` | 작업 순서 바꾸기 | `Alt+↑` / `Alt+↓` |

### 메모 저장 위치

메모는 `%LOCALAPPDATA%\StickyMemo`에 저장됩니다. 다른 PC로 옮기려면 프로그램을 종료한 다음 이 폴더를 새 PC의 같은 위치에 복사하세요. 메모의 출처로 웹 페이지나 창의 이름이 함께 저장될 수 있으며, 설정에서 끌 수 있습니다.

### 프로그램 지우기

설정에서 자동 실행을 끄고 프로그램을 종료한 다음 프로그램 폴더를 지웁니다. 메모까지 지우려면 위의 저장 폴더도 지우세요.

## 개발

### 폴더

| 폴더 | 내용 |
|---|---|
| `StickyMemo/App` | StickyMemo 소스 (C#, WPF, .NET 10) |
| `StickyMemo/Tests` | 실제 창을 띄워 확인하는 테스트 |
| `StickyMemo/Guide` | 사용 가이드 원본과 화면 이미지 |

### 빌드

.NET 10 SDK가 필요합니다.

```powershell
dotnet build StickyMemo/App
```

.NET을 설치하지 않은 PC에서도 실행되는 배포용 파일은 이렇게 만듭니다.

```powershell
dotnet publish StickyMemo/App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish
```

### 테스트

끝에 이름을 적으면 그 기능만 테스트합니다. 이름을 빼면 전체를 테스트합니다.

```powershell
dotnet run --project StickyMemo/Tests -- test-output range
```

이름: `sections` `images` `drawing` `blocks` `toolbar` `fold` `range` `hint` `startup` `rename`

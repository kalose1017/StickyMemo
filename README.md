# StickyMemo

작업 항목, 일정표, 이미지, 그림을 함께 담는 Windows용 스티커 메모 앱입니다. 메모는 PC에만 저장됩니다.

![메모 예시](StickyMemo/Guide/images/overview.png)

사용법은 [사용 가이드 PDF](StickyMemo/배포/StickyMemo%20사용%20가이드.pdf)에 있습니다.

## 폴더

| 폴더 | 내용 |
|---|---|
| `StickyMemo/App` | StickyMemo 소스 (C#, WPF, .NET 10) |
| `StickyMemo/Tests` | 실제 창을 띄워 확인하는 테스트 |
| `StickyMemo/Guide` | 사용 가이드 원본과 화면 이미지 |

## 빌드

.NET 10 SDK가 필요합니다.

```powershell
dotnet build StickyMemo/App
```

.NET을 설치하지 않은 PC에서도 실행되는 배포용 파일은 이렇게 만듭니다.

```powershell
dotnet publish StickyMemo/App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish
```

## 테스트

끝에 이름을 적으면 그 기능만 테스트합니다. 이름을 빼면 전체를 테스트합니다.

```powershell
dotnet run --project StickyMemo/Tests -- test-output range
```

이름: `sections` `images` `drawing` `blocks` `toolbar` `fold` `range` `hint` `startup` `rename`

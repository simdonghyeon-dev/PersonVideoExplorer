# Person Video Explorer

로컬 MP4에서 사람을 감지하고 사람별 등장 구간으로 이동해 재생하는 C# / WPF Windows 앱입니다. 영상은 외부로 전송하지 않습니다. 모델 준비 이후에는 인터넷 없이 CPU에서 분석합니다.

## 실행

프로젝트 위치: `D:\DEV\Project\PersonVideoExplorer`

1. `artifacts\win-x64\PersonVideoExplorer.exe` 실행 (게시 폴더가 있는 경우).
2. **MP4 열기** → 영상 미리보기, 재생·일시정지·슬라이더 탐색.
3. **분석 시작** → 전체 프레임 분석. 진행률과 처리한 영상 시각 표시. **취소**로 중단 가능.
4. 결과 행 클릭 또는 행 선택 후 Enter → 해당 사람 구간의 시작으로 이동하여 재생하며, 미리보기에 해당 사람의 감지 사각형을 표시합니다.

두 사람이 동시에 보이면 두 행으로 표시합니다. 시간은 영상 시작 기준 `mm:ss.fff`, 1시간 이상이면 `hh:mm:ss.fff`입니다. 등장 길이는 마지막 감지 시각에서 첫 감지 시각을 뺀 값이며 한 프레임만 감지되면 0입니다. 결과 행으로 재생한 구간은 종료 시각에 자동 일시정지합니다. 종료 여부를 100ms 타이머로 확인하므로 프레임 단위 정밀 정지는 아니며, 정지 시 위치를 종료 시각으로 맞춥니다. **재생** 버튼이나 슬라이더 직접 탐색은 구간 제한을 해제하여 일반 재생으로 전환합니다.

결과 표의 헤더를 클릭하면 사람 번호는 숫자로, 시작·종료·길이는 실제 시간 값으로 정렬합니다. 예상 프레임 수와 읽은 프레임 수가 다르거나 예상 수를 알 수 없으면 **전체 분석 여부 확인 필요** 경고를 유지하며 읽은 구간만 표시합니다. 이 경우 100% 완료로 보고하지 않습니다. 프레임 수는 VFR 등에서 추정값이므로 경고가 파일 손상을 확정하지 않으며, 수가 일치해도 모든 디코딩 오류를 배제하지는 못합니다.

## 개발 환경 및 빌드

- Windows x64, .NET **10 LTS SDK** 10.0.100 이상 권장.
- TFM `net10.0-windows`, RuntimeIdentifier `win-x64`, PlatformTarget `x64`.
- `global.json`은 SDK 10을 기준으로 더 높은 정식 SDK도 허용합니다. 개발 환경에 SDK 11.0.100이 설치되어 있어 이 SDK와 .NET 10 런타임으로 검증했습니다. SDK 11이 필수는 아닙니다.
- WPF를 지원하는 최신 Visual Studio 또는 .NET CLI. Visual Studio 2019로는 이 타깃을 빌드할 수 없습니다.
- 네이티브 OpenCV/ONNX 라이브러리 로딩 오류가 나면 Microsoft Visual C++ 2015–2022 Redistributable x64 설치를 확인하세요.

NuGet (버전 고정):

| 패키지 | 버전 | 용도 |
|---|---|---|
| OpenCvSharp4 | 4.13.0.20260627 | 프레임 디코딩, 리사이즈 |
| OpenCvSharp4.runtime.win | 4.13.0.20260627 | Windows x64 네이티브 OpenCV / FFmpeg 백엔드 |
| Microsoft.ML.OnnxRuntime | 1.30.0 | CPU ONNX 추론 |

```powershell
cd D:\DEV\Project\PersonVideoExplorer
.\scripts\Download-Model.ps1
dotnet restore PersonVideoExplorer.sln
dotnet build PersonVideoExplorer.sln -c Release
dotnet run --project src\PersonVideoExplorer.App -c Release
```

모델이 이미 포함되어 있다면 다운로드는 생략합니다. 다운로드 뒤 다시 빌드해야 모델이 실행 폴더에 복사됩니다. 선택적으로 실행 파일의 첫 번째 인자로 로컬 영상 경로를 전달할 수도 있습니다.

## 모델 출처 및 라이선스

**Megvii YOLOX-Tiny**, COCO의 `person` (클래스 0), 입력 `[1,3,416,416]`, 출력 `[1,3549,85]`인 공식 미디코딩 ONNX 모델을 사용합니다.

- [공식 ONNX 모델 목록](https://github.com/Megvii-BaseDetection/YOLOX/tree/main/demo/ONNXRuntime)
- [다운로드: yolox_tiny.onnx / 0.1.1rc0](https://github.com/Megvii-BaseDetection/YOLOX/releases/download/0.1.1rc0/yolox_tiny.onnx)
- [YOLOX 라이선스: Apache-2.0](https://github.com/Megvii-BaseDetection/YOLOX/blob/main/LICENSE), Copyright (c) 2021–2022 Megvii Inc.
- 소스 내 모델: `models\yolox_tiny.onnx`
- 실행 시 모델: `<실행 파일 폴더>\models\yolox_tiny.onnx`
- 라이선스 사본: `models\YOLOX-LICENSE.txt` (배포 시 함께 포함).
- SHA256: `427CC366D34E27FF7A03E2899B5E3671425C262EA2291F88BB942BC1CC70B0F7`

다운로드 스크립트가 SHA256을 검사합니다. 다른 YOLO 계열 모델은 전처리와 출력 구조가 달라 교체만으로 동작하지 않습니다. BGR, 0–255 float, CHW, 좌측 상단 letterbox 114, stride 8/16/32 디코딩, person confidence = objectness × person score, IoU 0.45 NMS를 적용합니다. CUDA 패키지나 GPU는 필요하지 않습니다.

## 추적과 구간 규칙

`MultiObjectTracker`는 .NET에서 직접 실행하는 다중 객체 추적기입니다. 완전한 ByteTrack 포팅은 아니며, 직접 구현한 일정 속도 예측 + Hungarian 전역 IoU 매칭 + 낮은 신뢰도 후보의 2차 매칭을 사용합니다.

- 신규 트랙 생성 신뢰도: 0.45 이상. 기존 트랙 연결 후보: 0.10 이상. 최소 IoU: 0.20.
- 동일 프레임의 사각형은 한 트랙에만 할당합니다. 감지 좌표·신뢰도·TrackId는 `TrackedDetection`으로 전달합니다.
- 감지가 없는 트랙은 영상 시간 기준 1초 유지 후 폐기합니다. 예측만 한 프레임은 등장 구간을 연장하지 않습니다.
- `SegmentBuilder`는 같은 TrackId의 실제 감지 간격이 **0.5초 이하**면 하나로 연결하고, 더 크면 같은 번호의 새 구간을 만듭니다.
- 분석마다 번호를 1부터 부여합니다. 새 TrackId는 새로운 사람 번호입니다.
- 번호는 사람의 신원이 아닙니다. 재식별(Re-ID)은 구현하지 않았습니다. 화면 이탈 뒤 재진입, 가림, 빠른 이동, 교차, 카메라 이동 때문에 동일인이 여러 번호가 되거나 번호가 바뀔 수 있습니다. 짧은 이탈은 위치가 맞으면 유지 중인 트랙과 연결될 수 있습니다.
- 작은 사람·어두운 장면·겹침에서 누락이나 오탐이 생길 수 있습니다. 일반 보행 영상의 추적 정확도 보증이나 벤치마크 결과는 아닙니다.

## 시간과 비동기 처리

OpenCvSharp를 **FFmpeg 백엔드로 고정**하고 각 프레임을 읽은 직후 `Get(VideoCaptureProperties.PosMsec)`의 double 값을 사용합니다. 이 값은 디코딩된 프레임 PTS/time_base에서 얻습니다. 정수형 `PosMsec` 편의 속성을 사용하지 않습니다. 첫 프레임 PTS를 빼 영상 시작을 0으로 맞춥니다. 프레임 번호 / 평균 FPS 계산을 구간 시각에 사용하지 않아 VFR에서 누적 오차가 생기지 않습니다.

없는 값·음수·중복·역행 타임스탬프는 오류로 중단하고 사용자에게 설명합니다. 진행률에만 추정 FrameCount를 사용하므로 VFR에서 백분율은 근사치이며 완료 시 100%입니다. 영상 스트림 시작과 오디오 시작이 다른 특수 편집 MP4는 Windows 재생기와 시간 원점이 다를 수 있어 추가 확인이 필요합니다.

`Task.Run`에서 프레임 읽기·추론·추적을 실행하고 `IProgress`로 UI에 진행률을 전달합니다. CancellationToken은 프레임 사이·전처리에서 확인하고 ONNX RunOptions.Terminate로 실행 중 추론도 취소합니다. 취소된 부분 결과는 완료 결과로 표시하지 않습니다. 창을 닫으면 분석 취소와 자원 해제를 기다립니다.

WPF `MediaElement`로 재생하므로 Windows 코덱을 사용합니다. H.264/AAC MP4를 권장합니다. 분석 디코더와 재생 디코더가 다르므로 분석할 수 있어도 Windows에서 재생할 수 없는 코덱이 있을 수 있습니다. 파일 없음, 모델 없음, 열기 실패, 빈 프레임, 모델 출력 형식 오류를 메시지로 안내하며 사람이 없으면 **감지된 사람 없음**을 표시합니다. OpenCV의 Read 실패는 EOF와 일부 중간 디코딩 오류를 구분하지 못하는 한계가 있습니다.

## Windows x64 배포

```powershell
dotnet publish src\PersonVideoExplorer.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:PublishTrimmed=false -o artifacts\win-x64
```

`artifacts\win-x64` **폴더 전체**를 배포하세요. .NET 10 런타임, 네이티브 DLL, FFmpeg videoio DLL, models 폴더가 필요합니다. WPF/ONNX/OpenCV 호환성을 위해 단일 파일·트리밍을 사용하지 않습니다. 런타임이 이미 있는 PC에서는 `--self-contained false`로 게시하고 .NET 10 Desktop Runtime x64를 설치할 수 있습니다. 종속 라이브러리 라이선스와 모델 라이선스를 유지하세요.

## 구성 및 검증

- `src/PersonVideoExplorer.App`: WPF 재생·분석 UI.
- `src/PersonVideoExplorer.Core`: 감지, 추적, 구간 생성, 분석 서비스.
- `tests/PersonVideoExplorer.Tests`: 별도 테스트 프레임워크 없이 실행하는 회귀·통합 검증 콘솔. 실패 시 비정상 종료합니다.

```powershell
# 합성 사각형 기반 추적/구간/시각 회귀 검증
dotnet run --project tests\PersonVideoExplorer.Tests -c Release
# 모델 및 테스트 영상이 준비된 경우 실제 추론까지 검증
dotnet run --project tests\PersonVideoExplorer.Tests -c Release -- models\yolox_tiny.onnx test-assets\two-people.mp4 test-assets\empty.mp4 test-assets\vfr.mp4
```

검증 결과와 남은 수동 검증은 `VALIDATION.md`를 참고하세요. 테스트 사진/영상은 제품 모델이나 사용자 영상이 아닙니다. 공개 두 사람 사진을 반복한 MP4로 기본 통합 경로를 검사했고, 실제 사람이 움직이는 다양한 현장의 추적 품질은 별도로 확인해야 합니다.

손상 영상까지 포함한 확장 검증:

```powershell
python scripts\Make-DamagedFixture.py
dotnet run --project tests\PersonVideoExplorer.Tests -c Release -- models\yolox_tiny.onnx test-assets\two-people.mp4 test-assets\empty.mp4 test-assets\vfr.mp4 test-assets\truncated.mp4
```

확장 검증은 합성 박스의 이동·교차·짧은 가림, 입력 버퍼 재사용 후 추론 일치, 잘린 MP4 경고를 검사합니다. 성능 출력은 모델 초기화를 포함한 처리 시간과 누적 관리 메모리 할당이며 네이티브 메모리나 최대 사용 메모리가 아닙니다. 감지기는 입력 텐서를 재사용하므로 인스턴스 하나를 여러 스레드에서 동시에 호출하지 마세요. 분석 서비스는 작업마다 별도 인스턴스를 사용합니다.

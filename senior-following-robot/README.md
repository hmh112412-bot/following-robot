# 노인 추종 로봇 · Unity + Python

원룸에서 사용자가 조작하는 노인을 로봇이 카메라 영상으로 추종합니다. 화장실 문을 통과하면 로봇은 밖에 머물고, 몸체 디스플레이에 **10초**를 표시합니다. 제한 시간 안에 퇴실하면 카운트를 취소하고, 계속 머무르면 화면 및 소리 경보가 발생합니다.

## 실행

**`StartDemo.cmd`를 더블클릭**합니다. Python 서버가 준비되면 Windows 시연 프로그램이 열립니다. Python 서버 창은 시연 중 열어 두십시오. 종료할 때는 시연 창을 닫고 서버 창에서 `Ctrl+C`를 누릅니다.

또는 PowerShell:

```powershell
cd C:\Users\uhyon\dev\senior-following-robot
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\start_demo.ps1
```

- **WASD / 방향키**: 노인 이동. W/위쪽은 화장실 방향(+Z)입니다.
- **R**: 아바타·로봇 위치와 서버 타이머 초기화.
- **C**: 전체 → 로봇 몸체 디스플레이 확대 → 노인 확대 시점 전환.
- 오른쪽 화면: 실제 로봇 카메라 입력, 검출 사각형, 추론 시간, 상태 및 카운트.
- 로봇 앞쪽 몸체 디스플레이: FOLLOW / WAIT + 남은 시간 / ALARM.
- 이 프로그램은 **시연 경보만** 발생시키며 실제 119 신고 기능은 없습니다.

### 시연 순서

1. 오른쪽 상태가 `FOLLOWING`이 되는지 확인합니다.
2. 노인을 화장실 입구(황동색 문턱)로 이동시킵니다. 로봇이 영상을 보고 따라옵니다.
3. 문을 완전히 통과하고 `BATHROOM • WAITING` 및 로봇의 카운트를 확인합니다.
4. 10초 이내에 문 밖으로 다시 나오면 경보 없이 `FOLLOWING`으로 돌아갑니다.
5. 다시 입실하고 10초 이상 머무르면 빨간 안내와 경보음이 나옵니다.
6. 경보 후 퇴실하면 경보가 해제됩니다. 새 시연은 R로 초기화할 수 있습니다.

## Unity 에디터에서 실행

Unity Hub에서 **`UnityProject` 폴더**를 프로젝트로 추가하고 Unity **6.3 LTS (6000.3.26f1)**로 엽니다. `Assets/Scenes/Apartment.unity`를 연 뒤 Play를 누릅니다. Python 서버는 별도로 실행합니다.

```powershell
.\scripts\start_server.ps1
```

PowerShell 실행 정책에 의해 스크립트가 차단되면 다음 명령을 사용합니다. 시스템 실행 정책을 영구 변경하지 않습니다.

```powershell
uv run --locked python -m uvicorn robot_ai.server:app --host 127.0.0.1 --port 8765
```

`Companion` 메뉴에서 장면 재생성, 학습 영상 추출, 미리보기 저장, Windows 빌드가 가능합니다. **장면 재생성은 해당 장면의 수동 편집 내용을 대체합니다.**

## 구현 구조

| 위치 | 역할 |
| --- | --- |
| `UnityProject/Assets/Scripts/ApartmentBuilder.cs` | 원룸, 침대, TV, 소파, 주방, 화장실, 노인·로봇 모델 |
| `ElderController.cs` | 굽은 자세, 허리를 짚는 오른팔, 좌우 다리와 왼팔 보행 |
| `RobotController.cs` | 영상에서 얻은 목표 위치로 A* 장애물 회피, 화장실 진입 제한 |
| `Simulation.cs` | RGB 전송, 몸체 표시, HUD, 10초 타이머, 경보음 |
| `robot_ai/vision.py` | YOLO 영상 검출, 단일 거주자 위치 연결, 발 위치의 지면 투영 |
| `robot_ai/state.py` | 문턱 양쪽 관측에 따른 방향 판정 및 출입 상태 머신 |
| `robot_ai/server.py` | Unity와 통신하는 로컬 FastAPI 서버 |
| `models/elder.pt` | 이 Unity 아바타 영상으로 추가 학습한 검출 모델 |
| `scripts/train_model.py` | YOLO11n 사전학습 가중치 기반 추가 학습 |
| `tests/` | 시간 경계·검출 누락·퇴실·재입실·API 검증 |
| `artifacts/` | 장면 미리보기, 모델 지표, 실제 시연 검증 기록 |

### AI가 받는 정보

Unity는 **320×240 RGB JPEG와 카메라 위치·방향·시야각**만 전송합니다. 노인의 Transform 좌표나 화장실 Trigger 결과를 AI 입력으로 보내지 않습니다. Python은 검출 상자의 발 위치를 지면에 투영해 사람의 위치를 추정합니다. 문 위치는 사전에 보정된 환경 정보입니다.

문턱은 `z=1.6`, 출입구는 `x=2.0..3.6`입니다. 문턱 ±0.12m의 완충 구간을 두고 바깥→안쪽 순서의 관측에 입실을, 안쪽→바깥 순서에 퇴실을 판정합니다. 오래된 관측, 큰 위치 점프, 문 밖의 이동, 단순 검출 누락은 입실로 처리하지 않습니다. 타이머는 단조 증가 시간을 사용합니다.

로봇에는 별도의 이동 금지 영역이 있어 검출이 틀려도 화장실에 들어갈 수 없습니다. 로봇 카메라 전용 차폐면은 문 안쪽 사생활 영역을 가립니다. 발표용 전체 시점에서는 내부를 볼 수 있습니다. 실시간 영상을 서버에 저장하지 않습니다.

서버 연결이 끊기면 로봇은 정지합니다. 이미 입실이 확인된 경우에는 Unity의 로컬 카운트와 경보가 계속 동작합니다. 서버가 재시작되어 기존 세션을 잃은 경우에는 R로 명시적으로 초기화합니다.

## 개발환경 및 재설치

- Windows `.venv`, Python 3.12, uv.
- PyTorch **CPU 빌드**. 별도 GPU 없이 실행합니다.
- `pyproject.toml`에 패키지 명세, `uv.lock`에 버전 고정.

```powershell
uv sync --locked
uv run python scripts/check_environment.py
uv run python -m pytest -q
```

### 모델 재학습

먼저 Unity의 `Companion > 2. Export synthetic training images`로 360장과 검출 라벨을 만듭니다. 학습 시에만 아바타 렌더 마스크로 정답 상자를 생성합니다. 실제 추종에는 이 정답이나 마스크를 사용하지 않습니다.

```powershell
uv run python scripts/train_model.py --epochs 25
```

최초 실행은 YOLO11n 사전학습 가중치를 다운로드합니다. 학습이 끝나면 `models/elder.pt`가 생성됩니다. 모델을 교체했으면 Python 서버를 재시작합니다. 장면·아바타 색상·카메라 구조를 크게 바꾸면 영상을 다시 생성하고 학습해야 합니다.

### 실제 영상 통합 검증

Python 서버를 켜고 아래 명령으로 자동 이동 시나리오를 실행합니다.

```powershell
.\Build\SeniorFollowingRobot.exe --smoke-test -logFile .\artifacts\smoke-player.log
```

입실, 조기 퇴실, 재입실, 10초 경보, 경보 후 퇴실, 로봇 경계 준수를 검사합니다. 결과는 `artifacts/smoke-result.json`, 위치·상태 기록은 `smoke-trace.csv`, 단계별 화면은 `smoke-*.png`입니다. 같은 실행 파일에 `--navigation-test`를 전달하면 가구 사이 순회·재검출·오입실 방지를 확인하고 `navigation-*` 파일에 기록합니다. 자동 시연의 실제 노인 위치는 로컬 검증 로그에만 기록되며 AI에는 전달되지 않습니다.

검증 결과와 모델 식별 정보는 [docs/verification.md](docs/verification.md)에 정리했습니다.

## 적용 범위

이 모델은 이 원룸과 한 명의 가상 노인에 맞춘 시뮬레이션 모델입니다. 실물 카메라·다중 인물·낙상 자체의 분류를 검증한 모델은 아닙니다. 타이머는 입실 인식 시점부터 시작하며, 검출 및 통신 지연만큼 실제 문턱 통과 시점과 차이가 날 수 있습니다. 문 근처에서 아바타가 완전히 가려져 출입 방향을 확인할 수 없으면 추정으로 타이머를 켜거나 끄지 않습니다.

## 참고 문서

- [Ultralytics 학습](https://docs.ultralytics.com/modes/train/)
- [uv의 PyTorch CPU 구성](https://docs.astral.sh/uv/guides/integration/pytorch/)

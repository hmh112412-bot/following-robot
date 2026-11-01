[senior-following-robot 이어가기 · 2026-10-27]
※ 답변은 한국어로 해 주세요. 저는 Windows PowerShell을 쓰고, Python 패키지는 uv로 관리해요.

## 프로젝트 개요
- 독거 어르신을 돕는 돌봄 로봇이에요. 실제 로봇은 없어서 Unity 6(6000.6.5f1)으로 시뮬레이션해요.
- AI는 Python(care_robot/)으로 만들고 Unity와 TCP 5005 포트로 통신해요.
- 모델: YOLOv8n + ByteTrack(사람 추적), YuNet + SFace(얼굴), ResNet18 Re-ID, YOLOv8n-pose(제스처/자세), faster-whisper(음성)
- 브랜치 first-revision. Unity 코드는 Assets/CareRobot, Python 코드는 care_robot/(care_helper.py가 시작점)
- 압축으로 옮긴 프로젝트라서 Library, care_robot\.venv 는 없어요. 처음에 다시 만들어야 해요.
- 압축 복사 때문에 git status에서 거의 모든 파일이 M으로 보일 수 있어요(줄바꿈 차이).

## 처음 할 일: 이 PC에서 실행 준비 (먼저 도와주세요)
1. Python 3.10 확인: `py -3.10 --version`. 없으면 `uv python install 3.10` 또는 python.org 3.10.11 설치
2. care_robot 폴더에서 가상환경 만들기
   - `uv venv --python 3.10 .venv` (python.org로 설치했으면 그 python.exe 경로를 --python 에)
   - `uv pip install --python .venv\Scripts\python.exe torch torchvision --index-url https://download.pytorch.org/whl/cpu`
   - `uv pip install --python .venv\Scripts\python.exe -r requirements.txt`
3. Assets 옆 PythonPaths.txt 두 줄을 이 PC 경로로 바꾸기
   - 1줄: <프로젝트>\care_robot\.venv\Scripts\python.exe
   - 2줄: <프로젝트>\care_robot
4. 확인: `.venv\Scripts\python.exe fall_sim_test.py` -> "3D 규칙: 9/9 통과"
5. Unity Hub에서 6000.6.5f1로 프로젝트 열기 (Library를 새로 만드느라 오래 걸림) -> ▶ 하면 화면에 Python ON

## 낙상 감지 동작 방식 (결정 사항)
- 낙상을 감지하면 로봇이 말을 걸고 10초 카운트다운
- 대답이 응급("도와줘", "119")이면 즉시 경보, 애매하면("아이고") 카운트다운 계속, 괜찮다고 하면 취소하고 추적으로 돌아감. 10초 동안 대답이 없어도 경보
- 경보는 화면 경고와 소리
- 테스트 키: F 넘어지기(다시 F 일어나기), L 천천히 눕기(다시 L), B 카운트만 시작, 7 괜찮아 / 8 아이고 / 9 살려줘, X 경보 해제

## 낙상 감지 v2 (3D 깊이 기반, 아직 커밋 안 함)
- Unity CareDepth.cs가 80×60 깊이 영상 + 카메라 위치/방향 + 바닥 높이를 보냄
- Python depth3d.py가 관절을 바닥 기준 3D로 바꾸고, fall_detect.py의 FallRules3D가 판단 (깊이가 없으면 2D 방식)
- 판단 핵심: 서 있다가 "누움"까지 내려간 시간. 기록상 F 1.0~1.5초, L 2.1~3.4초. 속도는 F와 L이 겹쳐서 보조로만 씀
- 참고 자료: github.com/alpha-gr/kinect-fall-detection, 분석 문서 https://claude.ai/artifact/Bt5L4vgdNYWygSsRBrxuiR

### 기록과 분석 도구 (care_robot 폴더에서)
- Unity에서 F/L 동작을 하면 care_robot\fall_logs\<시각>\*.npz 로 자동 기록 (앞 3초 포함)
- `.venv\Scripts\python.exe fall_analyze.py` : 가장 최근 기록 분석
  - notes: 장면마다 [F]/[L] 표시와 판단 이유, "F n번 중 m번" 합계
  - dist: 카메라~어르신 거리, 사람 네모 위치, 기록이 빈 구간(어르신 놓친 곳)
  - feat: F/L 장면별 엉덩이 높이가 내려간 양
- `.venv\Scripts\python.exe fall_replay.py fall_logs\<시각>` : 한 장씩 자세/높이/상태
- `.venv\Scripts\python.exe fall_sim_test.py` : 오프라인 시험 (9/9 통과해야 함)

### 2026-10-26에 찾아서 고친 것
1. CareFall.cs: 누운 자세 마지막에 팔 짚기(armOut)를 0으로. 팔이 아래로 뻗어 몸 전체가 떠 있었음 (누움 엉덩이 0.75 -> 0.45m)
2. CareDepth.cs: 바닥 광선을 뼈 캡슐을 끈 뒤에 쏨. 로봇이 가까우면 어르신 몸을 바닥(1.1m)으로 잡았음
3. CareBrain.cs: 너무 가까우면 어르신을 본 채 뒤로 물러남 (backOffMargin 0.5, backOffSpeed 0.6)
4. CareBrain.cs: 고개(카메라) 숙이기 UpdateHeadTilt (maxTilt 35, tiltSpeed 60). 카메라가 정면만 보면 바닥은 1.78m보다 먼 곳만 보여서 가까이 쓰러지면 몸이 잘렸음. 사람이 화면 아래로 내려가면 숙이고, 머리가 잘리면 듦
5. fall_detect.py 기준값: LOW_TOP 0.68, LOW_HIP 0.50, FALL_SPEED_MS 0.5, FAST_SEC_3D 1.8, STAGE_SEC_3D 1.0, LOW_MIN_SEC 0.25, LOW_GAP 0.5, HISTORY_SEC_3D 8.0
   - HISTORY_SEC_3D: 4초면 L(약 5초)에서 서 있던 장면이 빠져 "0.5초 만에 쓰러짐"으로 오판했음
6. tinker.obj.meta 7개 Read/Write 켬 (NavMesh "does not allow read access" 빨간 오류)

### 현재 상태
- 사용자 확인: 고개 숙이기로 쓰러진 몸 전체가 잘 보이고, F는 잘 감지됨. 화면 흔들림 괜찮음
- 마지막 기록(20261026_232413) 다시 보기: F 3/3 감지, L 1번 오판 -> 5번 수정 후 0번
- 아직 Unity에서 확인 안 한 것: L을 여러 번 했을 때 오판이 없는지(5번), NavMesh 빨간 오류가 사라졌는지(6번)

## 다음 할 일
1. 위 "실행 준비"
2. Unity ▶ -> F 여러 번, L 여러 번 -> `fall_analyze.py`로 최근 기록 분석 -> F를 다 잡고 L 오판이 없는지 확인
3. 2단계(나중에): Unity에서 학습 데이터를 자동으로 만들어 Random Forest 학습
4. 정리되면 커밋

## 보류 중
- 로봇이 화장실 문 앞에서 멈추게 하기 (화장실 벽 높이는 이미 높여 놨음)
- Tinkercad 모델의 Mesh Collider Convex 경고는 무시해도 됨

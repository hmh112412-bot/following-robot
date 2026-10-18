# 검증 기록

검증 환경: Windows, Unity 6000.3.26f1, Python 3.12.15, CPU 추론.

## 실행 결과

- Python 테스트: **12개 통과**. 검출 누락, 문턱 흔들림, 잘못된 경로, 오래된 관측, 위치 점프, 10초 경계, 조기 퇴실, 재입실, 경보 후 퇴실, 카메라 투영, 프레임 순서 및 초기화를 검증했습니다.
- Unity: C# 컴파일 및 Windows 실행 파일 빌드 성공.
- 실제 영상 시나리오: 입실 → 조기 퇴실 → 재입실 → 사생활 차폐 영역에서 10초 경과 → 경보 → 퇴실 해제 통과.
- 원룸 순회: 침대 앞, 거실, TV 주변, 주방 앞 이동 통과. 오입실 판정 없음. 기록된 시점의 98.8%에서 영상 목표를 검출했으며 마지막 추종 거리는 1.76m였습니다.
- 두 시나리오 모두 로봇의 화장실 금지 영역 침범 없음.

실제 영상 시나리오는 `Build/SeniorFollowingRobot.exe`와 Python HTTP 서버를 연결해 실행했습니다. 테스트 이동 경로는 검증용 아바타 제어에만 사용했고, 로봇의 목표 위치 및 출입 상태는 RGB 영상에서 계산했습니다.

## 학습 모델

- 기반 모델: YOLO11n, 이 아바타의 Unity 합성 영상으로 25 epoch 추가 학습.
- 총 360장: 학습 255장, 검증 105장(노인 포함 90장, 배경 15장).
- 검증 precision: 0.9993
- 검증 recall: 1.0000
- 검증 mAP50: 0.9950
- 검증 mAP50–95: 0.9528
- 최종 가중치 SHA-256: `aba147539c2eb51d1103afaaedbce68b0a9d0df4536089a9489b46a5e2e4feb5`

위 지표는 같은 시뮬레이션의 합성 영상 검증값입니다. 실물 노인·실제 원룸·낙상 분류의 정확도를 뜻하지 않습니다. 최종 장면은 가독성을 위해 조명을 낮췄으며, 변경된 조명에서도 실제 영상 통합 시나리오를 통과했습니다.

## 확인할 파일

- `artifacts/model-metrics.json`: 모델 검증 지표
- `artifacts/smoke-result.json`, `smoke-trace.csv`: 출입·경보 시나리오 결과 및 약 0.2초 간격 상태 기록
- `artifacts/navigation-result.json`, `navigation-trace.csv`: 원룸 순회 결과
- `artifacts/smoke-entry.png`, `smoke-alarm.png`: 카운트 및 경보 화면
- `artifacts/smoke-robot-display.png`, `smoke-elder-closeup.png`: 몸체 디스플레이 및 아바타 확대
- `artifacts/unity-build.log`: Unity 빌드 로그

프레임 전송·검출·표시에는 지연이 있습니다. 10초는 물리적인 문턱 통과 시점이 아니라 **입실을 인식한 시점**을 기준으로 하며, 서버와 Unity에서 단조 증가 시간을 사용합니다. CSV 기록은 약 0.2초 간격이므로 실제 경보 경계와 기록 시각 사이에 샘플 간격만큼 차이가 날 수 있습니다.

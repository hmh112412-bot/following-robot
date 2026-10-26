# 다른 Windows 컴퓨터에서 Python 연결하기

Unity 프로젝트를 받은 뒤 Unity Hub에서 이 프로젝트의 Unity 버전을 설치하고,
Python 3.10을 설치하세요. 프로젝트 루트(`Assets` 옆)에서
PowerShell로 다음 명령을 한 번 실행합니다.

```powershell
powershell -ExecutionPolicy Bypass -File .\setup-python.ps1
```

설치 스크립트는 프로젝트 안의 `care_robot/.venv`에 Python 환경을 만들고
`torch`, `torchvision`, `care_robot/requirements.txt`의 패키지를 설치합니다.
설치에는 인터넷 연결과 여유 디스크 공간이 필요합니다. CPU 버전을 설치하므로
NVIDIA GPU가 없는 컴퓨터에서도 실행할 수 있습니다.
패키지 버전과 하드웨어가 컴퓨터마다 다를 수 있어 실행 결과가 완전히 같다고 보장할 수는 없습니다.

Python 실행 파일을 직접 지정해야 하는 컴퓨터에서는 다음처럼 실행합니다.

```powershell
powershell -ExecutionPolicy Bypass -File .\setup-python.ps1 -PythonExe 'C:\Path\To\Python310\python.exe'
```

`PythonPaths.txt`의 두 경로는 프로젝트 루트를 기준으로 하므로 프로젝트를
다른 위치에 놓아도 수정할 필요가 없습니다. 이미 설치한 별도 Python 환경을
사용하려면 루트에 `PythonPaths.local.txt`를 만들고 첫 줄에 해당 `python.exe`의
전체 경로, 둘째 줄에 `care_robot`을 적으세요. 이 개인 설정 파일은 Git에서 제외됩니다.

`care_robot/models/care_items.pt`는 학습 후 만들어지는 물건 인식 모델입니다.
현재 저장소에는 없으므로 물건 인식 기능을 쓰려면 프로젝트의 데이터로 학습해야 합니다.
등록된 얼굴 정보(`care_robot/models/elder_face.npy`)도 개인별로 다시 등록해야 합니다.
카메라와 마이크는 해당 컴퓨터에서 사용할 수 있어야 하며, 음성·문장 모델은 첫 실행 시
추가 다운로드가 필요할 수 있습니다.

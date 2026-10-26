# 약통, 물컵 인식 모델 학습 (YOLO)
#
# 1) Unity 에서 ▶ -> K 키 -> Unity 프로젝트 폴더/Dataset 에 사진 + 정답이 만들어짐
# 2) 프로젝트의 care_robot 폴더에서 python care_train.py 실행
#    (경로를 안 주면 같은 프로젝트의 Dataset/data.yaml 사용)
# 3) 끝나면 models/care_items.pt 가 생기고, 다음 ▶ 부터 로봇이 이 모델로 물건을 찾음
#
# CPU 로 학습하면 오래 걸려요 (사진 600장, 30번 반복 = 30분~1시간+).
# 빨리 하려면 EPOCHS 를 줄이거나, Google Colab(무료 GPU)에서 돌리세요.

import os
import shutil
import sys

from ultralytics import YOLO

HERE = os.path.dirname(os.path.abspath(__file__))
DEFAULT_DATA = os.path.abspath(os.path.join(HERE, "..", "Dataset", "data.yaml"))

EPOCHS = 30        # 반복 횟수 (많을수록 정확, 오래 걸림)
IMGSZ = 640        # 사진 크기 (416 으로 줄이면 빨라짐)
BATCH = 16         # 메모리가 부족하면 8 로


def main():
    data = sys.argv[1] if len(sys.argv) > 1 else DEFAULT_DATA
    if not os.path.exists(data):
        print("data.yaml 을 찾을 수 없어요:", data)
        print('사용법: python care_train.py "Dataset/data.yaml 경로"')
        return

    model = YOLO(os.path.join(HERE, "yolov8n.pt"))  # 프로젝트에 들어 있는 모델에서 시작
    model.train(data=data, epochs=EPOCHS, imgsz=IMGSZ, batch=BATCH,
                project=os.path.join(HERE, "runs"), name="care_items", exist_ok=True)

    best = os.path.join(HERE, "runs", "care_items", "weights", "best.pt")
    os.makedirs(os.path.join(HERE, "models"), exist_ok=True)
    dst = os.path.join(HERE, "models", "care_items.pt")
    shutil.copy(best, dst)

    # 성능 확인 (발표 자료에 쓸 숫자)
    metrics = YOLO(dst).val(data=data, verbose=False)
    print("=" * 60)
    print("학습 완료 ->", dst)
    print("mAP50    : %.3f  (0.5 이상 겹치면 정답으로 칠 때 정확도)" % metrics.box.map50)
    print("mAP50-95 : %.3f" % metrics.box.map)
    print("결과 그래프:", os.path.join(HERE, "runs", "care_items"))
    print("=" * 60)


if __name__ == "__main__":
    main()

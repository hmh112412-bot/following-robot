# 딥러닝 눈: 로봇 카메라 사진 한 장을 보고
#   1) 약통, 물컵 찾기        : YOLO (Unity 합성 데이터로 직접 학습한 모델)
#   2) 사람 찾기 + 번호 붙이기 : YOLO + ByteTrack (미리 학습된 모델)
#   3) 얼굴로 어르신 확인      : YuNet(얼굴 검출) + SFace(얼굴 특징) (OpenCV 딥러닝 모델)
#   4) 옷차림으로 다시 찾기    : ResNet18 특징 벡터 (Re-ID)
#
# 하나가 안 되더라도 나머지는 동작하도록 각각 따로 준비한다.

import os
import urllib.request

import cv2
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
MODELS = os.path.join(HERE, "models")
os.makedirs(MODELS, exist_ok=True)

ITEM_MODEL = os.path.join(MODELS, "care_items.pt")        # care_train.py 가 만들어 줌
ELDER_FACE = os.path.join(MODELS, "elder_face.npy")       # E 키로 등록

YUNET_FILE = os.path.join(MODELS, "face_detection_yunet_2023mar.onnx")
SFACE_FILE = os.path.join(MODELS, "face_recognition_sface_2021dec.onnx")
YUNET_URL = "https://github.com/opencv/opencv_zoo/raw/main/models/face_detection_yunet/face_detection_yunet_2023mar.onnx"
SFACE_URL = "https://github.com/opencv/opencv_zoo/raw/main/models/face_recognition_sface/face_recognition_sface_2021dec.onnx"

FACE_MATCH = 0.363      # SFace 코사인 유사도: 이 값 이상이면 같은 사람 (OpenCV 권장값)
REID_MATCH = 0.75       # 옷차림 유사도: 이 값 이상이면 같은 사람으로 다시 연결


def _download(url, path):
    """모델 파일이 없으면 한 번만 내려받기"""
    if os.path.exists(path) and os.path.getsize(path) > 100_000:
        return True
    try:
        print("[vision] 내려받는 중:", os.path.basename(path))
        urllib.request.urlretrieve(url, path)
        ok = os.path.getsize(path) > 100_000
        if not ok:
            print("[vision] 파일이 이상해요. 아래 주소에서 직접 받아", MODELS, "에 넣어 주세요:\n ", url)
        return ok
    except Exception as e:
        print("[vision] 내려받기 실패:", e, "\n  직접 받아서", MODELS, "에 넣어 주세요:\n ", url)
        return False


# ============================================================
# 1) 약통, 물컵 찾기 (직접 학습한 YOLO)
# ============================================================
class ItemDetector:
    def __init__(self):
        self.model = None
        self.status = "none"
        if os.path.exists(ITEM_MODEL):
            try:
                from ultralytics import YOLO
                self.model = YOLO(ITEM_MODEL)
                self.status = "trained"
                print("[vision] 학습한 물건 모델 사용:", ITEM_MODEL)
            except Exception as e:
                self.status = "error"
                print("[vision] 물건 모델 불러오기 실패:", e)
        else:
            print("[vision] 아직 학습한 물건 모델이 없어요 (care_train.py 로 만들기)")

    def detect(self, frame, conf=0.4):
        if self.model is None:
            return []
        r = self.model.predict(frame, conf=conf, verbose=False)[0]
        out = []
        for b in r.boxes:
            x1, y1, x2, y2 = [float(v) for v in b.xyxy[0].tolist()]
            out.append({"name": self.model.names[int(b.cls[0])], "box": [x1, y1, x2, y2],
                        "conf": float(b.conf[0])})
        return out


# ============================================================
# 2) 사람 찾기 + 추적 번호 (YOLO + ByteTrack)
# ============================================================
class PersonTracker:
    def __init__(self):
        self.model = None
        self.status = "none"
        try:
            from ultralytics import YOLO
            self.model = YOLO("yolov8n.pt")     # 처음 한 번 자동으로 내려받음
            self.status = "ok"
        except Exception as e:
            self.status = "error"
            print("[vision] 사람 찾기 모델 실패:", e)

    def track(self, frame):
        """반환: [{"id": 번호, "box": [x1,y1,x2,y2]}]"""
        if self.model is None:
            return []
        r = self.model.track(frame, persist=True, classes=[0], conf=0.3,
                             tracker="bytetrack.yaml", verbose=False)[0]
        out = []
        if r.boxes is None:
            return out
        ids = r.boxes.id.tolist() if r.boxes.id is not None else [None] * len(r.boxes)
        for b, tid in zip(r.boxes, ids):
            x1, y1, x2, y2 = [float(v) for v in b.xyxy[0].tolist()]
            out.append({"id": int(tid) if tid is not None else -1, "box": [x1, y1, x2, y2]})
        return out


# ============================================================
# 3) 얼굴로 어르신 확인 (YuNet + SFace)
# ============================================================
class FaceID:
    def __init__(self):
        self.detector = None
        self.recognizer = None
        self.ref = None
        self.status = "none"
        ok1 = _download(YUNET_URL, YUNET_FILE)
        ok2 = _download(SFACE_URL, SFACE_FILE)
        if not (ok1 and ok2):
            self.status = "no model"
            return
        try:
            self.detector = cv2.FaceDetectorYN.create(YUNET_FILE, "", (320, 320), 0.6, 0.3, 5000)
            self.recognizer = cv2.FaceRecognizerSF.create(SFACE_FILE, "")
        except Exception as e:
            self.status = "error"
            print("[vision] 얼굴 모델 실패 (opencv-python 4.8 이상 필요):", e)
            return
        if os.path.exists(ELDER_FACE):
            self.ref = np.load(ELDER_FACE)
            self.status = "registered"
            print("[vision] 등록된 어르신 얼굴 불러옴")
        else:
            self.status = "not registered (E)"

    def detect(self, frame):
        """반환: 얼굴 배열 (N x 15). 없으면 빈 리스트"""
        if self.detector is None:
            return []
        h, w = frame.shape[:2]
        self.detector.setInputSize((w, h))
        _, faces = self.detector.detect(frame)
        return [] if faces is None else list(faces)

    def feature(self, frame, face):
        aligned = self.recognizer.alignCrop(frame, face)
        return self.recognizer.feature(aligned)

    def similarity(self, feat):
        if self.ref is None:
            return 0.0
        return float(self.recognizer.match(feat, self.ref, cv2.FaceRecognizerSF_FR_COSINE))

    def register(self, frame):
        """화면에서 가장 큰 얼굴을 어르신으로 저장"""
        if self.detector is None:
            print("[vision] 얼굴 모델이 없어서 등록할 수 없어요 (models 폴더 확인)")
            return False
        faces = self.detect(frame)
        if not faces:
            self.status = "no face in view"
            print("[vision] 얼굴이 안 보여요. 어르신이 로봇 쪽을 보게 한 뒤 다시 E")
            return False
        face = max(faces, key=lambda f: f[2] * f[3])
        self.ref = self.feature(frame, face)
        np.save(ELDER_FACE, self.ref)
        self.status = "registered"
        print("[vision] 어르신 얼굴 등록 완료 ->", ELDER_FACE)
        return True


# ============================================================
# 4) 옷차림 특징 (Re-ID): 사람 사진 -> 512개 숫자 묶음
# ============================================================
class ReID:
    def __init__(self):
        self.model = None
        self.status = "none"
        try:
            import torch
            import torchvision
            weights = torchvision.models.ResNet18_Weights.DEFAULT
            m = torchvision.models.resnet18(weights=weights)
            m.fc = torch.nn.Identity()
            m.eval()
            self.torch = torch
            self.model = m
            self.mean = np.array([0.485, 0.456, 0.406], np.float32)
            self.std = np.array([0.229, 0.224, 0.225], np.float32)
            self.status = "ok"
        except Exception as e:
            self.status = "error"
            print("[vision] Re-ID 모델 실패:", e)

    def embed(self, frame, box):
        if self.model is None:
            return None
        h, w = frame.shape[:2]
        x1, y1, x2, y2 = [int(v) for v in box]
        x1, y1 = max(0, x1), max(0, y1)
        x2, y2 = min(w, x2), min(h, y2)
        if x2 - x1 < 8 or y2 - y1 < 16:
            return None
        crop = cv2.cvtColor(frame[y1:y2, x1:x2], cv2.COLOR_BGR2RGB)
        crop = cv2.resize(crop, (128, 256)).astype(np.float32) / 255.0
        crop = (crop - self.mean) / self.std
        t = self.torch.from_numpy(crop.transpose(2, 0, 1)).unsqueeze(0)
        with self.torch.no_grad():
            v = self.model(t)[0].numpy()
        return v / (np.linalg.norm(v) + 1e-6)


# ============================================================
# 누구를 따라갈지 정하기
#   얼굴로 확인된 사람 -> 그 번호를 기억 -> 번호가 사라지면 옷차림으로 다시 찾기
# ============================================================
class TargetSelector:
    def __init__(self, reid_match=REID_MATCH):
        self.target_id = None
        self.ref_emb = None
        self.reid_match = reid_match

    def _remember(self, p):
        self.target_id = p["id"]
        e = p.get("emb")
        if e is not None:
            self.ref_emb = e if self.ref_emb is None else 0.9 * self.ref_emb + 0.1 * e
            self.ref_emb = self.ref_emb / (np.linalg.norm(self.ref_emb) + 1e-6)

    def update(self, persons, face_ready):
        """persons: [{"id","box","elder","sim","emb"}]
        반환: (따라갈 사람 또는 None, 찾은 방법)"""
        if not persons:
            return None, ""

        # 얼굴 등록이 안 돼 있으면: 가장 크게 보이는 사람
        if not face_ready:
            p = max(persons, key=lambda q: (q["box"][2] - q["box"][0]) * (q["box"][3] - q["box"][1]))
            self._remember(p)
            return p, "largest"

        # 1) 얼굴로 어르신 확인된 사람
        elders = [p for p in persons if p["elder"]]
        if elders:
            p = max(elders, key=lambda q: q["sim"])
            self._remember(p)
            return p, "face"

        # 2) 아까 그 번호가 아직 있으면 (등을 돌려도 위치로 계속 추적)
        for p in persons:
            if self.target_id is not None and p["id"] == self.target_id and p["id"] != -1:
                self._remember(p)
                return p, "track"

        # 3) 번호를 놓쳤으면 옷차림이 가장 비슷한 사람
        if self.ref_emb is not None:
            best, best_s = None, -1.0
            for p in persons:
                if p.get("emb") is None:
                    continue
                s = float(np.dot(self.ref_emb, p["emb"]))
                if s > best_s:
                    best, best_s = p, s
            if best is not None and best_s >= self.reid_match:
                self._remember(best)
                return best, "reid %.2f" % best_s

        return None, ""


# ============================================================
# 한 장 처리 (care_helper.py 가 부름)
# ============================================================
class CareVision:
    def __init__(self):
        print("[vision] 딥러닝 모델 준비 중... (처음엔 내려받느라 1~2분 걸릴 수 있어요)")
        self.items = ItemDetector()
        self.person = PersonTracker()
        self.face = FaceID()
        self.reid = ReID()
        self.selector = TargetSelector()
        print("[vision] 준비 완료 | items:", self.items.status, "| person:", self.person.status,
              "| face:", self.face.status, "| reid:", self.reid.status)

    def process(self, frame):
        items = self.items.detect(frame)
        tracks = self.person.track(frame)
        faces = self.face.detect(frame)
        face_ready = self.face.ref is not None

        persons = []
        for t in tracks:
            x1, y1, x2, y2 = t["box"]
            p = {"id": t["id"], "box": t["box"], "elder": False, "sim": 0.0, "emb": None}
            # 이 사람 몸 위쪽 절반에 있는 얼굴
            if face_ready:
                for f in faces:
                    fx, fy = f[0] + f[2] / 2, f[1] + f[3] / 2
                    if x1 <= fx <= x2 and y1 <= fy <= (y1 + y2) / 2:
                        s = self.face.similarity(self.face.feature(frame, f))
                        if s > p["sim"]:
                            p["sim"] = s
                            p["elder"] = s >= FACE_MATCH
            p["emb"] = self.reid.embed(frame, t["box"])
            persons.append(p)

        target, by = self.selector.update(persons, face_ready)

        reply = {
            "items": items,
            "persons": [{"id": p["id"], "box": p["box"], "elder": p["elder"], "sim": p["sim"]} for p in persons],
            "target": {"found": target is not None,
                       "box": target["box"] if target else [0, 0, 0, 0],
                       "id": target["id"] if target else -1,
                       "by": by},
            "status": {"items": self.items.status, "face": self.face.status, "person": self.person.status},
        }
        return reply

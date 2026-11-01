# 낙상 대응 흐름: 항상 지켜보기 -> 낙상 -> 10초 카운트 (대답 듣기) -> 해제 또는 응급 경보
#
#   watch     : 따라가며 지켜보는 중 (fall_detect 가 낙상을 찾음)
#   countdown : 낙상 감지. 10초 동안 대답을 계속 들음
#               응급 요청 ("살려줘", "119")  -> 바로 경보
#               애매함 ("아이고", "아야")    -> 카운트 계속
#               괜찮음 ("괜찮아")            -> 카운트 해제, 다시 지켜보기
#               10초 동안 괜찮다는 말 없음   -> 경보
#   alert     : 응급 경보 (Unity 화면 경고 + 소리). Unity X 키로 해제
#
# Unity 테스트 키: 7 "괜찮아" / 8 "아이고..." / 9 "살려줘" 를 말한 것처럼 보냄, B 강제 카운트 시작

import queue
import threading
import time

from depth3d import DepthView
from fall_detect import FallDetector
from reply_classify import LABEL_KO, EMERGENCY, OK, ReplyClassifier

COUNT_SEC = 10.0
LISTEN_SEC = 2.5          # 한 번에 듣는 길이 (받아 적는 시간 포함 10초 안에 3번쯤)


class FallMonitor:
    def __init__(self, voice):
        self.voice = voice
        self.detector = FallDetector()
        self.classifier = ReplyClassifier()
        self.replies = queue.Queue()     # (글자, 어디서) - 마이크 스레드와 Unity 테스트 키가 넣음
        self.state = "watch"
        self.deadline = 0.0
        self.event_id = 0
        self.reason = ""
        self.heard = ""
        self.heard_class = ""
        self.heard_by = ""
        self.last = {"say": None, "reset": None, "test": None}

    @property
    def status(self):
        return "%s | %s | %s" % (self.detector.status, self.classifier.status, self.state)

    # ---------------- 상태 바꾸기 ----------------
    def _start_countdown(self, reason):
        self.state = "countdown"
        self.deadline = time.time() + COUNT_SEC
        self.event_id += 1
        self.reason = reason
        self.heard = self.heard_class = self.heard_by = ""
        while not self.replies.empty():
            self.replies.get_nowait()
        print("[fall] 낙상 감지! %s -> %d초 카운트 시작" % (reason, COUNT_SEC))
        threading.Thread(target=self._listen_loop, args=(self.event_id,), daemon=True).start()

    def _alert(self, reason):
        self.state = "alert"
        self.reason = reason
        print("[fall] ★ 응급 경보 ★", reason)

    def _back_to_watch(self, why):
        print("[fall] 해제:", why)
        self.state = "watch"
        self.reason = why

    def _listen_loop(self, event_id):
        """카운트가 끝날 때까지 마이크로 계속 듣기"""
        while self.state == "countdown" and self.event_id == event_id:
            text = self.voice.record_text(LISTEN_SEC) if self.voice is not None else None
            if text is None:
                time.sleep(0.3)          # 음성 인식 준비 전이거나 다른 듣기 중
                continue
            if text and self.state == "countdown" and self.event_id == event_id:
                self.replies.put((text, "mic"))

    # ---------------- Unity 에서 온 값 ----------------
    def _read_unity(self, info):
        def changed(key, value):
            if self.last[key] is None:
                self.last[key] = value
                return False
            if value != self.last[key]:
                self.last[key] = value
                return True
            return False

        if changed("reset", info.get("fallReset", 0)) and self.state != "watch":
            self._back_to_watch("Unity 에서 해제 (X)")
            self.detector.reset()
        if changed("test", info.get("fallTest", 0)) and self.state == "watch":
            self._start_countdown("테스트 (B 키)")
        if changed("say", info.get("sayId", 0)):
            text = info.get("say", "")
            if text and self.state == "countdown":
                self.replies.put((text, "key"))

    # ---------------- 매 사진마다 ----------------
    def update(self, frame, target, info, paused=False):
        """target: care_vision 이 고른 따라갈 사람. paused: 화장실 안이라 카메라로 볼 수 없음.
        반환: Unity 로 보낼 낙상 정보"""
        self._read_unity(info)
        if paused and self.state == "watch":
            if self.detector.posture != "-":
                self.detector.reset()          # 나오신 뒤 예전 자세와 이어 붙이지 않게
                self.detector.posture = "-"
        else:
            box = target.get("box") if target and target.get("found") else None
            ev = self.detector.update(frame, box, view=DepthView.make(info), label=info.get("elderPose", ""),
                                      motion=info.get("elderMotion", ""))
            if ev is not None and self.state == "watch":
                self._start_countdown(ev["reason"])

        if self.state == "countdown":
            while not self.replies.empty():
                text, src = self.replies.get_nowait()
                r = self.classifier.classify(text)
                if r is None:
                    continue
                self.heard, self.heard_class, self.heard_by = text, r["label"], r["by"]
                print("[fall] 대답 '%s' -> %s (%s, %s)" % (text, LABEL_KO[r["label"]], r["by"], src))
                if r["label"] == EMERGENCY:
                    self._alert("응급 요청: '%s'" % text)
                    break
                if r["label"] == OK:
                    self._back_to_watch("괜찮다고 대답함: '%s'" % text)
                    break
                # 애매함 -> 카운트 계속
            if self.state == "countdown" and time.time() >= self.deadline:
                self._alert("%d초 동안 괜찮다는 대답이 없음" % COUNT_SEC)

        return {
            "state": self.state,
            "remain": max(0.0, self.deadline - time.time()) if self.state == "countdown" else 0.0,
            "eventId": self.event_id,
            "reason": self.reason,
            "heard": self.heard,
            "heardClass": LABEL_KO.get(self.heard_class, ""),
            "heardBy": self.heard_by,
            "posture": self.detector.posture,
            "note": self.detector.rules.note,
        }

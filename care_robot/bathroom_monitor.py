# 화장실 안전 대기: 상시 추적 -> 화장실 입실 -> 문 앞 10초 대기 -> 안부 묻고 5초 대답 듣기 -> 해제 또는 경보
#
#   follow    : 평소처럼 따라다니는 중. 입실을 찾음
#   door_wait : 어르신이 화장실 안. 로봇은 문 앞에서 문을 등지고 10초 기다림 (안은 보지 않고 소리만 들음)
#               응급 말 ("살려줘", "119") -> 바로 경보, 그 밖의 말은 무시
#   check     : "어르신, 괜찮으세요?" 묻고 5초 동안 대답을 들음
#               괜찮음 ("괜찮아")         -> door_wait 로 돌아가 10초 새로 시작 (나오실 때까지 10초마다 다시 물음)
#               애매함 ("아이고")         -> 한 번 더 묻고 5초 다시 기다림
#               응급 요청                 -> 바로 경보
#               대답 없음 / 알아듣지 못함 -> 5초 지나면 경보 (문이 닫혀 작게 들리는 경우 포함)
#   alert     : 경보 (Unity 화면 경고 + 소리). Unity X 키로 해제
#   어르신이 나오시면 (follow 가 아닌 어느 상태에서든) 바로 follow 로 돌아감
#
# 입실 : Unity 위치로 화장실 영역 안 + 카메라가 어르신을 1.5초 넘게 못 봄
# 퇴실 : Unity 위치로 영역 밖 0.5초, 또는 카메라가 어르신을 1초 넘게 계속 봄
#
# Unity 테스트 키: J 화장실 들어가기/나오기 (위치와 상관없이), 7 8 9 대답, X 경보 해제

import queue
import threading
import time

from reply_classify import LABEL_KO, AMBIGUOUS, EMERGENCY, OK, ReplyClassifier

WAIT_SEC = 10.0           # 문 앞에서 기다린 뒤 묻기까지
REPLY_SEC = 5.0           # 물은 뒤 대답을 기다리는 시간
LOST_SEC = 1.5            # 영역 안에서 카메라가 이만큼 못 보면 입실
OUT_SEC = 0.5             # 영역 밖에 이만큼 있으면 퇴실
SEEN_SEC = 1.0            # 카메라가 이만큼 계속 보면 퇴실
LISTEN_SEC = 2.5          # 한 번에 듣는 길이
ASK_TEXT = "어르신, 괜찮으세요?"


class BathroomMonitor:
    def __init__(self, voice, classifier=None, clock=time.time):
        self.voice = voice
        self.classifier = classifier if classifier is not None else ReplyClassifier()
        self.clock = clock
        self.replies = queue.Queue()     # (글자, 어디서) - 마이크 스레드와 Unity 테스트 키가 넣음
        self.state = "follow"
        self.deadline = 0.0
        self.visit_id = 0
        self.ask_id = 0                  # 물을 때마다 1 증가 -> Unity 가 말풍선 + 소리
        self.asked_again = False
        self.reason = ""
        self.heard = self.heard_class = self.heard_by = ""
        self.last_seen = 0.0
        self.seen_since = None
        self.out_since = None
        self.last = {"say": None, "reset": None}

    @property
    def inside(self):
        return self.state != "follow"

    @property
    def status(self):
        return "bath: " + self.state

    # ---------------- 상태 바꾸기 ----------------
    def _enter(self, reason):
        self.visit_id += 1
        self.asked_again = False
        self.reason = reason
        self.heard = self.heard_class = self.heard_by = ""
        self.seen_since = self.out_since = None
        self._wait()
        print("[bath] 화장실 입실: %s -> 문 앞에서 %d초 대기" % (reason, WAIT_SEC))
        if self.voice is not None:
            threading.Thread(target=self._listen_loop, args=(self.visit_id,), daemon=True).start()

    def _wait(self):
        self.state = "door_wait"
        self.deadline = self.clock() + WAIT_SEC

    def _ask(self):
        self.state = "check"
        self.deadline = self.clock() + REPLY_SEC
        self.ask_id += 1
        print("[bath] \"%s\" -> %d초 대답 기다림" % (ASK_TEXT, REPLY_SEC))

    def _alert(self, reason):
        self.state = "alert"
        self.reason = reason
        print("[bath] ★ 경보 ★", reason)

    def _back_to_follow(self, why):
        print("[bath] 해제:", why)
        self.state = "follow"
        self.reason = why
        self.visit_id += 1               # 듣기 스레드 멈춤

    def _listen_loop(self, visit_id):
        """화장실에 계신 동안 마이크로 계속 듣기"""
        while self.state in ("door_wait", "check") and self.visit_id == visit_id:
            text = self.voice.record_text(LISTEN_SEC)
            if text is None:
                time.sleep(0.3)          # 음성 인식 준비 전이거나 다른 듣기 중
                continue
            if text and self.visit_id == visit_id:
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

        if changed("reset", info.get("fallReset", 0)) and self.state == "alert":
            self._back_to_follow("Unity 에서 해제 (X)")
        if changed("say", info.get("sayId", 0)):
            text = info.get("say", "")
            if text and self.state in ("door_wait", "check"):
                self.replies.put((text, "key"))

    # ---------------- 입실 / 퇴실 ----------------
    def _track(self, target, info, now, busy):
        test = bool(info.get("bathTest", False))
        in_zone = bool(info.get("inBath", False)) or test
        seen = bool(target and target.get("found"))
        if seen:
            self.last_seen = now
        if self.state == "follow":
            if busy:
                return
            if test:
                self._enter("테스트 (J 키)")
            elif in_zone and not seen and now - self.last_seen >= LOST_SEC:
                self._enter("화장실 영역에서 어르신이 보이지 않음")
            return

        if not in_zone:
            self.out_since = self.out_since or now
            if now - self.out_since >= OUT_SEC:
                self._back_to_follow("어르신이 나오심 (위치)" if not test else "테스트 끝 (J 키)")
                return
        else:
            self.out_since = None
        if seen and not test:
            self.seen_since = self.seen_since or now
            if now - self.seen_since >= SEEN_SEC:
                self._back_to_follow("어르신이 나오심 (카메라 %s)" % target.get("by", ""))
        else:
            self.seen_since = None

    # ---------------- 매 사진마다 ----------------
    def update(self, target, info, busy=False):
        """target: care_vision 이 고른 어르신. busy: 낙상 대응 중이면 새 입실을 시작하지 않음.
        반환: Unity 로 보낼 화장실 정보"""
        now = self.clock()
        self._read_unity(info)
        if self.state != "alert":
            self._track(target, info, now, busy)

        while self.state in ("door_wait", "check") and not self.replies.empty():
            text, src = self.replies.get_nowait()
            r = self.classifier.classify(text)
            if r is None:
                continue                 # 알아듣지 못한 소리는 대답 없음과 같음
            if self.state == "door_wait" and r["label"] != EMERGENCY:
                continue                 # 묻기 전에는 응급 말만 봄
            self.heard, self.heard_class, self.heard_by = text, r["label"], r["by"]
            print("[bath] 대답 '%s' -> %s (%s, %s)" % (text, LABEL_KO[r["label"]], r["by"], src))
            if r["label"] == EMERGENCY:
                self._alert("응급 요청: '%s'" % text)
            elif r["label"] == OK:
                self._wait()
                print("[bath] 괜찮다고 하심 -> 다시 %d초 대기" % WAIT_SEC)
            elif r["label"] == AMBIGUOUS and not self.asked_again:
                self.asked_again = True
                self._ask()

        if self.state == "door_wait" and now >= self.deadline:
            self.asked_again = False
            self._ask()
        elif self.state == "check" and now >= self.deadline:
            self._alert("물은 뒤 %d초 동안 대답이 없음" % REPLY_SEC)

        return {
            "state": self.state,
            "remain": max(0.0, self.deadline - now) if self.state in ("door_wait", "check") else 0.0,
            "askId": self.ask_id,
            "ask": ASK_TEXT,
            "reason": self.reason,
            "heard": self.heard,
            "heardClass": LABEL_KO.get(self.heard_class, ""),
            "heardBy": self.heard_by,
        }

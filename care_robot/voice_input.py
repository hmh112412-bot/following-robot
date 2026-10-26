# 음성 요청: 마이크로 3초 듣고 -> 글자로 바꾸고(Whisper 딥러닝) -> 명령 찾아 명령 상자에 넣기
#
#   "약 줘", "약 먹을 시간"   -> 약통 + 물컵 (약 시간)
#   "물 줘", "컵 가져와"      -> 물컵
#   "따라와", "이리 와"       -> 따라다니기
#   "그만", "멈춰", "기다려"  -> 모두 멈춤
#   "취소"                   -> 심부름만 취소
#
# Unity 에서 V 키를 누르면 Python 이 듣기 시작함
# 낙상 카운트 중에는 fall_monitor.py 가 record_text() 로 대답을 계속 들음

import threading

import command_box

SAMPLE_RATE = 16000
RECORD_SEC = 3
MODEL_SIZE = "base"     # tiny 로 바꾸면 빠르지만 덜 정확
SILENCE_RMS = 0.01      # 소리 크기가 이보다 작으면 조용한 것으로 보고 받아 적지 않음

STOP_WORDS = ["따라오지마", "따라오지말", "그만", "멈춰", "기다려", "거기있어", "스톱"]
FOLLOW_WORDS = ["따라와", "따라오", "이리와", "같이가", "같이와"]
CANCEL_WORDS = ["취소"]
MED_WORDS = ["약"]                      # 약은 물과 같이 -> 약통 + 물컵
CUP_WORDS = ["물컵", "컵", "물"]


def parse_command(text):
    """반환: (종류, 물건) 예: ("fetch", "medtime"), ("follow", None), (None, None)"""
    t = text.replace(" ", "")
    for w in STOP_WORDS:
        if w in t:
            return "stop", None
    for w in FOLLOW_WORDS:
        if w in t:
            return "follow", None
    for w in CANCEL_WORDS:
        if w in t:
            return "cancel", None
    for w in MED_WORDS:
        if w in t:
            return "fetch", "medtime"
    for w in CUP_WORDS:
        if w in t:
            return "fetch", "cup"
    return None, None


class VoiceInput:
    def __init__(self):
        self.status = "voice: loading"
        self.model = None
        self.busy = False
        threading.Thread(target=self._load, daemon=True).start()

    def _load(self):
        try:
            from faster_whisper import WhisperModel
            self.model = WhisperModel(MODEL_SIZE, device="cpu", compute_type="int8")
            self.status = "voice: ready (V)"
            print("[voice] 음성 인식 준비 완료. Unity 에서 V 를 누르고 말하세요")
        except Exception as e:
            self.status = "voice: error"
            print("[voice] 음성 인식을 불러오지 못했습니다:", e)

    def start_listening(self):
        if self.model is None:
            print("[voice] 아직 준비 중이에요. 잠시 후 다시 V")
            return
        if self.busy:
            return
        self.busy = True
        threading.Thread(target=self._listen, daemon=True).start()

    def _listen(self):
        try:
            import sounddevice as sd
            self.status = "voice: listening..."
            print(f"[voice] 듣는 중... ({RECORD_SEC}초)")
            audio = sd.rec(int(RECORD_SEC * SAMPLE_RATE), samplerate=SAMPLE_RATE, channels=1, dtype="float32")
            sd.wait()
            self.status = "voice: thinking..."
            text = self._transcribe(audio.flatten())
            print(f"[voice] 들은 말: '{text}'")

            kind, item = parse_command(text)
            if kind == "fetch":
                command_box.put_fetch(item, "voice")
            elif kind == "cancel":
                command_box.put_cancel("voice")
            elif kind == "follow":
                command_box.put_follow("voice")
            elif kind == "stop":
                command_box.put_stop("voice")
            else:
                print("[voice] 알아들은 명령이 없어요. V 를 누르고 다시 말해 주세요")
        except Exception as e:
            print("[voice] 오류:", e)
        finally:
            self.busy = False
            if self.model is not None:
                self.status = "voice: ready (V)"

    def _transcribe(self, audio):
        segments, _ = self.model.transcribe(audio, language="ko", beam_size=1, vad_filter=True)
        return "".join(s.text for s in segments).strip()

    def record_text(self, seconds):
        """seconds 동안 듣고 받아 적은 글자 반환 (조용하면 ""). 다른 듣기 중이거나 준비 전이면 None"""
        if self.model is None or self.busy:
            return None
        self.busy = True
        try:
            import numpy as np
            import sounddevice as sd
            self.status = "voice: listening (fall)"
            audio = sd.rec(int(seconds * SAMPLE_RATE), samplerate=SAMPLE_RATE, channels=1, dtype="float32")
            sd.wait()
            audio = audio.flatten()
            if float(np.sqrt(np.mean(audio ** 2))) < SILENCE_RMS:
                return ""
            self.status = "voice: thinking (fall)"
            return self._transcribe(audio)
        except Exception as e:
            print("[voice] 대답 듣기 오류:", e)
            return None
        finally:
            self.busy = False
            self.status = "voice: ready (V)"

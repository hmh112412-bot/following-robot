# 어르신 대답 3분류: Whisper 가 받아 적은 문장 -> 응급 / 애매함 / 괜찮음
#
#   1) 단어 안전장치 : "살려", "119", "도와" 같은 확실한 말은 바로 응급
#                      "괜찮아", "별거 아냐" 는 괜찮음 ("안 괜찮아" 는 응급)
#                      "아이고", "아야", "아파" 는 애매함 -> 10초 카운트 계속
#   2) 문장 의미 모델 : 단어에 안 걸린 말은 한국어 문장 임베딩(ko-sroberta)으로
#                      아래 예시 문장들과 뜻이 가장 가까운 쪽으로 분류
#   3) 자신 없으면 애매함 -> 카운트가 계속 흐르다가 10초가 지나면 경보 (안전 쪽)
#
# 문장 의미 모델 설치 (한 번만, 처음 실행할 때 모델 약 400MB 내려받음):
#   uv pip install --python .venv\Scripts\python.exe sentence-transformers
# 설치 안 돼 있어도 단어 안전장치만으로 동작함

import re
import threading

EMBED_MODEL = "jhgan/ko-sroberta-multitask"
MIN_SIM = 0.55            # 가장 가까운 예시와의 유사도가 이보다 낮으면 애매함
MIN_MARGIN = 0.06         # 1등과 2등 차이가 이보다 작으면 애매함

EMERGENCY, AMBIGUOUS, OK = "emergency", "ambiguous", "ok"
LABEL_KO = {EMERGENCY: "응급 요청", AMBIGUOUS: "애매함", OK: "괜찮음"}

# ---------------- 1) 단어 안전장치 (띄어쓰기 없이 비교) ----------------
EMERGENCY_WORDS = ["살려", "도와", "119", "일일구", "구급", "앰뷸런스", "응급", "병원",
                   "못일어나", "일어날수가없", "일어날수없", "못움직", "움직일수가없", "움직일수없",
                   "숨이안", "숨을못", "숨막", "피가", "의사", "신고", "죽겠", "죽을것", "큰일",
                   "사람불러", "불러줘", "불러주", "전화해", "전화좀"]
NOT_OK_WORDS = ["안괜찮", "괜찮지않", "괜찮지가않", "괜찮을리", "안괜찬", "괜찬지않"]
OK_WORDS = ["괜찮", "괜찬", "괜춘", "별거아니", "별거아냐", "별거없", "별일아니", "별일없", "문제없",
            "멀쩡", "안다쳤", "안다친", "안아파", "안아프", "아프지않", "아프진않", "일없", "혼자일어날", "일어날수있",
            "걱정마", "걱정하지마", "걱정안해", "됐어", "됐다", "오케이", "ok"]
AMBIGUOUS_WORDS = ["아이고", "아이구", "어이구", "아고", "아야", "아파", "아프", "아이씨", "으윽", "윽",
                   "어지러", "깜짝"]

# Whisper 가 조용할 때 지어내는 말 (대답 없음으로 침)
HALLUCINATIONS = ["시청해주셔서", "시청해", "구독", "좋아요", "자막", "mbc", "kbs", "sbs", "뉴스", "영상편집"]

# ---------------- 2) 의미 비교용 예시 문장 (늘릴수록 좋아짐) ----------------
EXAMPLES = {
    EMERGENCY: [
        "도와줘", "살려줘", "119 불러줘", "구급차 불러줘", "병원에 데려가 줘", "일어날 수가 없어",
        "너무 아파서 못 움직이겠어", "숨을 못 쉬겠어", "가슴이 너무 아파", "피가 나", "다리가 부러진 것 같아",
        "머리를 세게 부딪혔어", "아들한테 전화해 줘", "사람 좀 불러 줘", "정신이 없어", "죽을 것 같아",
    ],
    AMBIGUOUS: [
        "아이고", "아야", "아파라", "아이고 허리야", "어휴", "잠깐만", "음", "어지러워", "깜짝이야",
        "아이고 무릎이야", "좀 아프네", "어떡하지", "글쎄", "모르겠어",
    ],
    OK: [
        "괜찮아", "별거 아냐", "난 괜찮아", "괜찮으니까 걱정 마", "안 다쳤어", "멀쩡해", "혼자 일어날 수 있어",
        "그냥 미끄러졌어 괜찮아", "아무렇지도 않아", "문제없어", "됐어 신경 쓰지 마", "괜찮다니까",
        "조금 놀랐을 뿐이야", "다친 데 없어",
    ],
}


def _norm(text):
    return re.sub(r"[\s\.,!?~…·'\"\-]+", "", text or "").lower()


def keyword_label(text):
    """단어 안전장치. 반환: (분류, 이유) 또는 (None, "")"""
    t = _norm(text)
    for w in EMERGENCY_WORDS:
        if w in t:
            return EMERGENCY, "단어 '%s'" % w
    for w in NOT_OK_WORDS:
        if w in t:
            return EMERGENCY, "단어 '%s'" % w
    ok = next((w for w in OK_WORDS if w in t), None)
    # "안아파", "아프지 않아" 의 "아파" 는 아프다는 뜻이 아니므로 빼고 봄
    rest = t
    for w in ("안아파", "안아프", "아프지않", "아프진않"):
        rest = rest.replace(w, "")
    pain = next((w for w in AMBIGUOUS_WORDS if w in rest), None)
    if ok and pain:
        return AMBIGUOUS, "괜찮다면서 '%s' (애매함)" % pain
    if ok:
        return OK, "단어 '%s'" % ok
    if pain:
        return AMBIGUOUS, "단어 '%s'" % pain
    return None, ""


def is_hallucination(text):
    t = _norm(text)
    return any(h in t for h in HALLUCINATIONS)


class ReplyClassifier:
    def __init__(self, use_model=True):
        self.model = None
        self.example_vecs = None
        self.status = "reply: words only"
        self._lock = threading.Lock()
        if use_model:
            self.status = "reply: loading"
            threading.Thread(target=self._load, daemon=True).start()

    def _load(self):
        try:
            from sentence_transformers import SentenceTransformer
            model = SentenceTransformer(EMBED_MODEL, device="cpu")
            vecs = {k: model.encode(v, normalize_embeddings=True) for k, v in EXAMPLES.items()}
            with self._lock:
                self.model, self.example_vecs = model, vecs
            self.status = "reply: ai ready"
            print("[reply] 대답 분류 모델 준비 완료 (" + EMBED_MODEL + ")")
        except ImportError:
            self.status = "reply: words only"
            print("[reply] sentence-transformers 가 없어서 단어 안전장치로만 분류합니다")
            print("        설치: uv pip install --python .venv\\Scripts\\python.exe sentence-transformers")
        except Exception as e:
            self.status = "reply: words only"
            print("[reply] 대답 분류 모델을 불러오지 못했습니다 (단어로만 분류):", e)

    def classify(self, text):
        """반환: {"label": emergency/ambiguous/ok, "by": 이유, "sim": 유사도} 또는 None(대답 없음)"""
        if not _norm(text) or is_hallucination(text):
            return None
        label, why = keyword_label(text)
        if label is not None:
            return {"label": label, "by": why, "sim": 1.0}
        with self._lock:
            model, vecs = self.model, self.example_vecs
        if model is None:
            return {"label": AMBIGUOUS, "by": "단어에 없음 (의미 모델 없음)", "sim": 0.0}
        v = model.encode([text], normalize_embeddings=True)[0]
        scores = {k: float((m @ v).max()) for k, m in vecs.items()}
        ranked = sorted(scores.items(), key=lambda kv: -kv[1])
        (best, s1), (_, s2) = ranked[0], ranked[1]
        if s1 < MIN_SIM or s1 - s2 < MIN_MARGIN:
            return {"label": AMBIGUOUS, "by": "AI 자신 없음 (%s %.2f)" % (LABEL_KO[best], s1), "sim": s1}
        return {"label": best, "by": "AI 의미 비교 %.2f" % s1, "sim": s1}

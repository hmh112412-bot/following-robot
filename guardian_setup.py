"""돌봄 로봇 보호자 알림 설정 (처음 한 번만 실행)

응급 상황(낙상, 혈압 위기 등)이 생기면 Unity 가 내 카카오톡으로 "나에게 보내기" 메시지를 보낸다.
이 스크립트는 그 열쇠(토큰)를 받아서 GuardianAlert.txt 에 저장한다.

실행 (프로젝트 폴더에서):  python guardian_setup.py
  - 추가 설치 필요 없음 (파이썬 기본 기능만 사용)
  - GuardianAlert.txt 에는 내 카카오 열쇠가 들어가므로 GitHub 에 올리지 않는다 (.gitignore 에 있음)

미리 할 일 (카카오 개발자 사이트, 5분)
  1. https://developers.kakao.com 로그인 -> 내 애플리케이션 -> 애플리케이션 추가 (이름 아무거나)
  2. 앱 키 -> REST API 키 복사
  3. 카카오 로그인 -> 활성화 ON, Redirect URI 에 https://localhost 등록
  4. 동의항목 -> "카카오톡 메시지 전송(talk_message)" -> 선택 동의로 설정
  5. (보안 -> Client Secret 을 켰다면 그 값도 준비)
"""

import json
import os
import urllib.error
import urllib.parse
import urllib.request
import webbrowser

HERE = os.path.dirname(os.path.abspath(__file__))
CFG = os.path.join(HERE, "GuardianAlert.txt")


def load():
    cfg = {}
    if os.path.exists(CFG):
        with open(CFG, encoding="utf-8") as f:
            for line in f:
                line = line.strip()
                if line and not line.startswith("#") and "=" in line:
                    k, v = line.split("=", 1)
                    cfg[k.strip()] = v.strip()
    return cfg


def save(cfg):
    with open(CFG, "w", encoding="utf-8") as f:
        f.write("# 돌봄 로봇 보호자 알림 설정 (GitHub 에 올리지 마세요)\n")
        for k, v in cfg.items():
            f.write(f"{k}={v}\n")


def post(url, data, headers=None):
    body = urllib.parse.urlencode(data).encode("utf-8")
    req = urllib.request.Request(url, data=body, headers=headers or {})
    req.add_header("Content-Type", "application/x-www-form-urlencoded;charset=utf-8")
    try:
        with urllib.request.urlopen(req, timeout=15) as r:
            return r.status, json.loads(r.read().decode("utf-8"))
    except urllib.error.HTTPError as e:
        return e.code, e.read().decode("utf-8", "replace")


def ask(prompt, default=""):
    v = input(f"{prompt}{f' [{default}]' if default else ''}: ").strip()
    return v or default


def setup_kakao(cfg):
    print("\n=== 카카오톡 나에게 보내기 ===")
    key = ask("REST API 키", cfg.get("kakao_rest_key", ""))
    secret = ask("Client Secret (안 켰으면 그냥 Enter)", cfg.get("kakao_client_secret", ""))
    redirect = ask("Redirect URI", cfg.get("kakao_redirect_uri", "https://localhost"))

    url = "https://kauth.kakao.com/oauth/authorize?" + urllib.parse.urlencode({
        "client_id": key, "redirect_uri": redirect, "response_type": "code", "scope": "talk_message"})
    print("\n아래 주소가 브라우저에서 열려요. 카카오 로그인 -> 동의하고 계속하기")
    print(url)
    webbrowser.open(url)
    print("\n동의하면 '연결할 수 없음' 같은 빈 페이지가 떠요 (정상).")
    print("그 페이지 주소창의 주소 전체를 복사해서 붙여 넣으세요 (https://localhost/?code=... 로 시작)")
    pasted = ask("주소")
    code = urllib.parse.parse_qs(urllib.parse.urlparse(pasted).query).get("code", [pasted])[0]

    data = {"grant_type": "authorization_code", "client_id": key, "redirect_uri": redirect, "code": code}
    if secret:
        data["client_secret"] = secret
    status, res = post("https://kauth.kakao.com/oauth/token", data)
    if status != 200:
        print("\n[실패] 열쇠를 받지 못했어요:", res)
        print("REST API 키, Redirect URI, 동의항목(talk_message)을 다시 확인하세요.")
        return False

    cfg["kakao_rest_key"] = key
    if secret:
        cfg["kakao_client_secret"] = secret
    else:
        cfg.pop("kakao_client_secret", None)
    cfg["kakao_redirect_uri"] = redirect
    cfg["kakao_access_token"] = res["access_token"]
    cfg["kakao_refresh_token"] = res["refresh_token"]
    save(cfg)
    print("열쇠 저장 완료:", CFG)
    return True


def test_kakao(cfg):
    tpl = {"object_type": "text",
           "text": "🔔 [테스트] 돌봄 로봇 보호자 알림 설정 완료\n응급 상황이면 이 채팅방으로 알려 드려요.",
           "link": {"web_url": "https://www.kakao.com", "mobile_web_url": "https://www.kakao.com"},
           "button_title": "확인"}
    status, res = post("https://kapi.kakao.com/v2/api/talk/memo/default/send",
                       {"template_object": json.dumps(tpl, ensure_ascii=False)},
                       {"Authorization": "Bearer " + cfg["kakao_access_token"]})
    if status == 200:
        print("테스트 메시지 보냄 -> 카카오톡 '나와의 채팅'을 확인하세요")
    else:
        print("[실패] 테스트 메시지:", res)


def main():
    cfg = load()
    print("돌봄 로봇 보호자 알림 설정")
    print("저장 위치:", CFG)

    if ask("\n카카오톡으로 받을까요? (y/n)", "y").lower().startswith("y"):
        if setup_kakao(cfg):
            test_kakao(cfg)

    print("\n(선택) ntfy 앱 푸시도 받으려면 폰에 ntfy 앱을 깔고 같은 주제 이름을 구독하세요.")
    topic = ask("ntfy 주제 이름 (안 쓰면 Enter, 남이 못 맞히게 길게)", cfg.get("ntfy_topic", ""))
    if topic:
        cfg["ntfy_topic"] = topic
    save(cfg)

    print("\n끝! Unity ▶ 후 F9 를 누르면 테스트 알림이 와요.")


if __name__ == "__main__":
    main()

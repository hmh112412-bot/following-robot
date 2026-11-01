# 돌봄 로봇의 Python 쪽 (창 없이 뒤에서 동작)
#
#   눈 : 로봇 카메라 사진 -> 딥러닝 (약통/물컵 YOLO, 사람 추적, 얼굴, Re-ID)
#   귀 : Unity V 키 -> 3초 듣기 -> Whisper -> 요청
#   손 : Unity H 키 -> 웹캠 손짓 (한 손 = 따라와, 두 손 = 멈춤)
#   낙상 : 로봇 카메라 포즈 -> 낙상 판단 -> 10초 동안 대답 듣고 분류 -> 해제 또는 응급 경보 (fall_monitor.py)
#   화장실 : 입실 -> 문 앞 10초 대기 -> 안부 묻고 5초 대답 듣기 -> 해제 또는 경보 (bathroom_monitor.py)
#   판단과 운전은 Unity(CareBrain)가 함
#
# 실행: Unity ▶ 를 누르면 CarePythonLauncher 가 자동 실행 (PythonPaths.txt 필요)
#       직접 실행:  python care_helper.py
# 종료: Unity ■ (자동 실행일 때) 또는 Ctrl + C

import base64
import time

import cv2

import command_box
from bathroom_monitor import BathroomMonitor
from care_link import PORT, open_server, recv_packet, send_reply
from care_vision import CareVision
from fall_monitor import FallMonitor
from gesture_input import GestureInput
from voice_input import VoiceInput

CAM_W, CAM_H = 240, 180


def new_request_id():
    return int(time.time() * 1000) % 2_000_000_000


def small_cam_jpg(frame):
    ok, jpg = cv2.imencode(".jpg", cv2.resize(frame, (CAM_W, CAM_H)), [cv2.IMWRITE_JPEG_QUALITY, 60])
    return base64.b64encode(jpg.tobytes()).decode("ascii") if ok else ""


def main():
    try:
        server = open_server()
    except OSError as e:
        print("[오류] 포트", PORT, "를 다른 Python 이 쓰고 있어요.")
        print("       cmd 에서  taskkill /F /IM python.exe  실행 후 다시 ▶ 하세요. (", e, ")")
        return

    voice = VoiceInput()
    gesture = GestureInput()
    vision = CareVision()
    fall = FallMonitor(voice)
    bath = BathroomMonitor(voice, fall.classifier)

    state = {"req": None, "sent": False}

    def pump():
        """명령 상자(음성, 손짓)에 쌓인 요청 -> Unity 로 보낼 요청"""
        for c in command_box.get_all():
            state["req"] = {"id": new_request_id(), "type": c["type"],
                            "item": c.get("item") or "", "source": c["source"]}
            state["sent"] = False
            print(f"[{c['source']}] 요청 -> Unity:", c["type"], c.get("item") or "")

    print("=" * 60)
    print(" care_helper 실행 중. Unity 에서 ▶ 를 누르세요 (포트", PORT, ")")
    print("=" * 60)

    try:
        while True:
            conn, addr = server.accept()
            print("Unity 연결됨:", addr)
            conn.settimeout(5.0)
            last = {"register": None, "listen": None, "gesture": False}
            if state["sent"]:
                state["req"] = None
            frames, t0 = 0, time.time()

            while True:
                try:
                    frame, info = recv_packet(conn)
                except OSError:
                    frame = None
                if frame is None:
                    print("Unity 연결 끊김 (▶ 를 멈춘 경우 정상)")
                    break

                # Unity 키 따라 하기 (숫자가 바뀌었을 때만)
                for key in ("register", "listen"):
                    v = info.get(key, 0)
                    if last[key] is None:
                        last[key] = v
                    elif v != last[key]:
                        last[key] = v
                        if key == "register":
                            vision.face.register(frame)
                        else:
                            voice.start_listening()
                want = bool(info.get("gesture", False))
                if want != last["gesture"]:
                    last["gesture"] = want
                    if want != gesture.running:
                        gesture.toggle()

                pump()
                reply = vision.process(frame)
                reply["status"]["voice"] = voice.status
                reply["status"]["gesture"] = gesture.status
                reply["bath"] = bath.update(reply["target"], info, busy=fall.state != "watch")
                reply["status"]["bath"] = bath.status
                reply["fall"] = fall.update(frame, reply["target"], info, paused=bath.inside)
                reply["status"]["fall"] = fall.status
                reply["cam"] = small_cam_jpg(gesture.frame) if (gesture.running and gesture.frame is not None) else ""
                if state["req"] is not None:
                    reply["request"] = state["req"]
                    state["sent"] = True
                send_reply(conn, reply)

                frames += 1
                if time.time() - t0 >= 10.0:
                    t = reply["target"]
                    print("[care] %.1f fps | items %d | persons %d | target %s %s | fall %s %s | bath %s" %
                          (frames / (time.time() - t0), len(reply["items"]), len(reply["persons"]),
                           "O" if t["found"] else "-", t["by"], fall.state, fall.detector.posture, bath.state))
                    frames, t0 = 0, time.time()

            conn.close()
            if gesture.running:
                gesture.toggle()
    except KeyboardInterrupt:
        print("종료합니다")
    finally:
        gesture.running = False
        server.close()


if __name__ == "__main__":
    main()

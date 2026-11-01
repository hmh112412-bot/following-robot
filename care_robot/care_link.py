# Unity 와 주고받는 통신 도구
#
# Unity -> Python: [정보 크기 4바이트] + [정보(JSON)] + [사진 크기 4바이트] + [사진(JPG)]
#                  + 정보에 "depth" 가 있으면 [깊이 크기 4바이트] + [깊이(float16, m, 0 = 없음)]
#                    -> info["_depth"] 에 (세로, 가로) 숫자 배열로 넣어 줌 (CareDepth.cs)
# Python -> Unity: [답 크기 4바이트] + [답(JSON)]

import json
import socket
import struct

import cv2
import numpy as np

HOST = "127.0.0.1"
PORT = 5005


def open_server():
    """Unity 연결을 기다릴 서버. 예전 Python 이 이 번호를 쓰고 있으면 에러(OSError)"""
    server = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    if hasattr(socket, "SO_EXCLUSIVEADDRUSE"):      # 윈도우: 두 Python 이 같이 잡지 못하게
        server.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
    else:
        server.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    server.bind((HOST, PORT))
    server.listen(1)
    return server


def _recv_exact(conn, n):
    buf = b""
    while len(buf) < n:
        try:
            chunk = conn.recv(n - len(buf))
        except socket.timeout:
            continue
        if not chunk:
            return None
        buf += chunk
    return buf


def _recv_block(conn):
    head = _recv_exact(conn, 4)
    if head is None:
        return None
    return _recv_exact(conn, struct.unpack(">I", head)[0])


def recv_packet(conn):
    """반환: (frame, info). 연결이 끊기면 (None, None)"""
    info_bytes = _recv_block(conn)
    if info_bytes is None:
        return None, None
    jpg = _recv_block(conn)
    if jpg is None:
        return None, None
    try:
        info = json.loads(info_bytes.decode("utf-8"))
    except (UnicodeDecodeError, json.JSONDecodeError):
        info = {"depth": "?"} if b'"depth":{' in info_bytes else {}   # 깊이 덩어리는 읽어서 버림 (순서 안 꼬이게)
    d = info.get("depth")
    if d is not None:
        raw = _recv_block(conn)
        if raw is None:
            return None, None
        if not isinstance(d, dict):
            d = {}
        w, h = int(d.get("w", 0)), int(d.get("h", 0))
        if w > 0 and h > 0 and len(raw) == w * h * 2:
            info["_depth"] = np.frombuffer(raw, "<f2").astype(np.float32).reshape(h, w)
    frame = None
    if len(jpg) > 0:                      # 빈 사진이 오면 건너뛰기 (Unity 시작/멈춤 순간)
        try:
            frame = cv2.imdecode(np.frombuffer(jpg, np.uint8), cv2.IMREAD_COLOR)
        except cv2.error:
            frame = None
    if frame is None:
        frame = np.zeros((480, 640, 3), np.uint8)
    return frame, info


def send_reply(conn, message):
    data = json.dumps(message).encode("utf-8")
    conn.sendall(struct.pack(">I", len(data)) + data)

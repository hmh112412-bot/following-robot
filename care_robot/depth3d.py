# 깊이 영상 -> 3D (바닥 기준, 단위 m)
#
#   Unity CareDepth 가 보낸 작은 깊이 영상(기본 80 x 60) + 카메라 위치/방향 + 바닥 높이로
#   사진 속 한 점(관절)이나 사람 네모 안의 점들을 "세상 좌표" 로 바꿈
#
#   좌표: x, z = 바닥 위 위치 (m), y = 바닥에서의 높이 (m)
#   -> 로봇이 움직이거나 고개를 돌려도, 어르신이 카메라 쪽으로 넘어져도 높이는 그대로 맞음
#
# 참고: alpha-gr/kinect-fall-detection (Kinect 깊이로 바닥 평면 + 3D 특징)

import math

import numpy as np

FLOOR_EPS = 0.03          # 바닥에서 이 높이(m)보다 낮은 점은 바닥으로 보고 뺌
NEAR_DEPTH = 0.5          # 관절 깊이 고를 때: 사람 앞면 깊이에서 이 거리(m) 안의 점만


class DepthView:
    """한 장의 깊이 영상. 만들 수 없으면 make() 가 None"""

    def __init__(self, depth, meta, img_w, img_h, vfov):
        self.d = depth
        self.meta = dict(meta, img_w=img_w, img_h=img_h, vfov=vfov)     # 기록(fall_logs)용
        self.h, self.w = depth.shape
        self.img_w, self.img_h = float(img_w), float(img_h)
        tan_v = math.tan(math.radians(vfov) / 2)
        tan_h = tan_v * self.img_w / self.img_h
        R = np.asarray(meta["rot"], np.float32).reshape(3, 3)
        pos = np.asarray(meta["pos"], np.float32)
        floor = float(meta["floor"])

        # 격자 칸마다 카메라 기준 방향 (Unity 카메라: x 오른쪽, y 위, z 앞)
        i = (np.arange(self.w) + 0.5) / self.w
        j = (np.arange(self.h) + 0.5) / self.h
        xl = (2 * i - 1) * tan_h
        yl = (1 - 2 * j) * tan_v
        local = np.stack(np.broadcast_arrays(xl[None, :], yl[:, None], np.ones((1, 1))), -1) * depth[..., None]
        world = local @ R.T + pos
        world[..., 1] -= floor
        self.xyz = world                      # (세로, 가로, 3)
        self.valid = depth > 0

    @staticmethod
    def make(info):
        """care_link 가 넣어 준 info["_depth"] 로 만들기. 깊이가 없으면 None"""
        depth = info.get("_depth")
        meta = info.get("depth")
        if depth is None or not isinstance(meta, dict):
            return None
        try:
            return DepthView(depth, meta, info.get("width", 640), info.get("height", 480), info.get("vfov", 60.0))
        except (KeyError, ValueError, TypeError):
            return None

    def _cell(self, u, v):
        return (min(max(int(u / self.img_w * self.w), 0), self.w - 1),
                min(max(int(v / self.img_h * self.h), 0), self.h - 1))

    def point(self, u, v, ref_depth=None):
        """사진 좌표 (u, v) -> 3D 점. 주변 3x3 칸 중 가장 가까운 면 (관절이 몸 가장자리면 뒤 벽이 잡히지 않게)"""
        ci, cj = self._cell(u, v)
        best = None
        for j in range(max(cj - 1, 0), min(cj + 2, self.h)):
            for i in range(max(ci - 1, 0), min(ci + 2, self.w)):
                z = self.d[j, i]
                if z <= 0 or (ref_depth is not None and abs(z - ref_depth) > NEAR_DEPTH):
                    continue
                if best is None or z < self.d[best]:
                    best = (j, i)
        return None if best is None else self.xyz[best]

    def cloud(self, box, anchor=None, radius=1.1):
        """사람 네모 안의 점들 (바닥 빼고). anchor(3D 점)가 있으면 바닥 위 거리 radius(m) 안만 -> 뒤 벽, 가구 빼기"""
        x1, y1, x2, y2 = box
        i1, j1 = self._cell(x1, y1)
        i2, j2 = self._cell(x2, y2)
        pts = self.xyz[j1:j2 + 1, i1:i2 + 1].reshape(-1, 3)
        ok = self.valid[j1:j2 + 1, i1:i2 + 1].reshape(-1) & (pts[:, 1] > FLOOR_EPS)
        pts = pts[ok]
        if anchor is not None and len(pts):
            dx, dz = pts[:, 0] - anchor[0], pts[:, 2] - anchor[2]
            pts = pts[dx * dx + dz * dz < radius * radius]
        return pts


def tilt_from_up(vec):
    """벡터와 위쪽(바닥에 수직) 사이 각도. 0 = 똑바로 섬, 90 = 바닥과 나란히"""
    n = float(np.linalg.norm(vec))
    if n < 1e-6:
        return None
    return math.degrees(math.acos(min(1.0, abs(float(vec[1])) / n)))


def pca_axis(pts):
    """점들이 가장 길게 퍼진 방향과 길쭉한 정도 (첫째 / 둘째 고윳값)"""
    if len(pts) < 10:
        return None, None
    c = np.cov((pts - pts.mean(0)).T)
    val, vec = np.linalg.eigh(c)
    return vec[:, -1], float(val[-1] / (val[-2] + 1e-6))

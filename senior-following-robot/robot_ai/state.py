"""Doorway crossing requires measured positions on BOTH sides of the threshold.
No observation / occlusion / timeout can ever be interpreted as an entry or exit.
"""
from dataclasses import dataclass
import math

@dataclass
class DoorMonitor:
    timeout: float = 10.0
    entered_at: float | None = None
    outside_at: float | None = None
    inside_at: float | None = None
    last_point: tuple[float, float] | None = None
    last_seen: float | None = None
    cycle: int = 0
    event: str = "none"
    # Door at z=1.6, opening x=2.0..3.6. Hysteresis avoids boundary jitter.
    door_z: float = 1.6
    margin: float = 0.12

    def observe(self, point: tuple[float, float] | None, now: float):
        self.event = "none"
        if point is None:
            return
        x, z = point
        if not all(math.isfinite(v) for v in point):
            return
        if self.last_seen is not None and now - self.last_seen > 2.0:
            self.outside_at = self.inside_at = None
            self.last_point = None
        if self.last_point is not None:
            dt = max(now - self.last_seen, 0.01)
            if math.dist(point, self.last_point) > max(0.65, 2.5 * dt):
                # Reject detector jumps; re-acquire without carrying crossing evidence.
                self.outside_at = self.inside_at = None
                self.last_point, self.last_seen = point, now
                return
        self.last_point, self.last_seen = point, now
        if not 1.95 <= x <= 3.65 or not 0.35 <= z <= 2.5:
            self.outside_at = self.inside_at = None
            return
        if z < self.door_z - self.margin:
            self.outside_at = now
            if self.entered_at is not None and self.inside_at is not None and now - self.inside_at <= 2.0:
                self.entered_at = None
                self.inside_at = None
                self.event = "exit"
        elif z > self.door_z + self.margin:
            self.inside_at = now
            if self.entered_at is None and self.outside_at is not None and now - self.outside_at <= 2.0:
                self.entered_at = now
                self.outside_at = None
                self.cycle += 1
                self.event = "entry"

    def snapshot(self, now: float):
        elapsed = max(0.0, now - self.entered_at) if self.entered_at is not None else 0.0
        return dict(state="alarm" if self.entered_at is not None and elapsed >= self.timeout else "waiting" if self.entered_at is not None else "following",
                    elapsed=elapsed, remaining=max(0.0, self.timeout - elapsed) if self.entered_at is not None else self.timeout,
                    cycle=self.cycle, event=self.event)

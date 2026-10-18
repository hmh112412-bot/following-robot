from robot_ai.state import DoorMonitor

def enter(m, t=0):
    m.observe((2.8, 1.3), t)
    m.observe((2.8, 1.9), t + 0.4)

def test_missing_detection_does_not_mean_entry():
    m = DoorMonitor()
    m.observe((2.8, 1.3), 0)
    m.observe(None, 100)
    assert m.snapshot(100)["state"] == "following"

def test_alarm_at_exact_deadline_and_occlusion_keeps_timer():
    m = DoorMonitor(); enter(m)
    m.observe(None, 8)
    assert m.snapshot(10.399)["state"] == "waiting"
    assert m.snapshot(10.4)["state"] == "alarm"

def test_return_cancels_and_reentry_starts_fresh():
    m = DoorMonitor(); enter(m)
    m.observe((2.8, 1.9), 4)
    m.observe((2.8, 1.3), 4.4)
    assert m.event == "exit"
    assert m.snapshot(99)["state"] == "following"
    m.observe((2.8, 1.9), 4.8)
    assert m.cycle == 2 and m.snapshot(5)["state"] == "waiting"

def test_outside_door_crossing_and_jitter_do_not_trigger():
    m = DoorMonitor()
    for i,z in enumerate([1.3,1.9,1.3,1.9]): m.observe((0,z),i)
    for i,z in enumerate([1.59,1.61,1.6,1.65]): m.observe((2.8,z),10+i)
    assert m.entered_at is None

def test_stale_evidence_and_teleport_do_not_trigger():
    m = DoorMonitor()
    m.observe((2.8, 1.3),0); m.observe((2.8,1.9),5)
    assert m.entered_at is None
    m = DoorMonitor()
    m.observe((2.8,0.4),0); m.observe((2.8,2.4),0.1)
    assert m.entered_at is None

def test_exit_after_alarm():
    m = DoorMonitor(); enter(m)
    assert m.snapshot(20)["state"] == "alarm"
    m.observe((2.8,1.9),20); m.observe((2.8,1.3),20.4)
    assert m.snapshot(21)["state"] == "following"

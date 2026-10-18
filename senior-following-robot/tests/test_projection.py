import pytest
from robot_ai.server import CameraCalibration
from robot_ai.vision import ground_point

def test_ground_projection_uses_camera_not_actor():
    c=CameraCalibration(position=[0,1,0],forward=[0,0,1],right=[1,0,0],up=[0,1,0],fov=90)
    assert ground_point([140,90,180,180],c,320,240)==pytest.approx((0,2))

def test_horizon_and_invalid_calibration():
    c=CameraCalibration(position=[0,1,0],forward=[0,0,1],right=[1,0,0],up=[0,1,0],fov=90)
    assert ground_point([140,10,180,110],c,320,240) is None
    with pytest.raises(ValueError):
        CameraCalibration(position=[float('nan'),1,0],forward=[0,0,1],right=[1,0,0],up=[0,1,0],fov=90)

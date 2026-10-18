from pathlib import Path
from unittest.mock import patch
import json
import cv2
import numpy as np
import pytest
from fastapi.testclient import TestClient
from robot_ai.server import app

class FakeDetector:
    path=Path('test-model.pt')
    previous=None
    def detect(self,image): return None

@pytest.fixture
def client():
    with patch('robot_ai.server.Detector',FakeDetector):
        with TestClient(app) as c: yield c

def frame(client,session,sequence=1,image=None):
    if image is None: image=cv2.imencode('.jpg',np.zeros((240,320,3),np.uint8))[1].tobytes()
    return client.post('/frame',files={'image':('frame.jpg',image,'image/jpeg')},data={
        'camera':json.dumps(dict(position=[0,1,0],forward=[0,0,1],right=[1,0,0],up=[0,1,0],fov=72)),
        'session':session,'sequence':sequence})

def test_no_detection_does_not_start_timer(client):
    session=client.post('/reset').json()['session']
    response=frame(client,session)
    assert response.status_code==200
    assert response.json()['state']=='following'
    assert not response.json()['detected']

def test_old_session_and_duplicate_frames_rejected(client):
    old=client.post('/reset').json()['session']
    new=client.post('/reset').json()['session']
    assert frame(client,old).status_code==409
    assert frame(client,new).status_code==200
    assert frame(client,new).status_code==409

def test_invalid_image_rejected(client):
    session=client.post('/reset').json()['session']
    assert frame(client,session,image=b'not an image').status_code==422

def test_reset_clears_waiting_state(client):
    m=app.state.monitor
    m.observe((2.8,1.3),0);m.observe((2.8,1.9),.4)
    assert client.get('/state').json()['state']=='alarm'
    client.post('/reset')
    assert client.get('/state').json()['state']=='following'

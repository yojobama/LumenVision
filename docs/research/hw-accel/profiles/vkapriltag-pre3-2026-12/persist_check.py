#!/usr/bin/env python3
"""On the Pi: GPU detector options set over the API take effect, survive a service restart, and can be switched off again.
python3 persist_check.py frames-cov   (pose 47 is a tag with a covered corner, which only hull quads find)"""
import json
import subprocess
import sys
import time

from lv_bench import make_sink, req, save_calibration
from simcam import DEVICE, Feeder

truth = json.load(open(sys.argv[1] + '/poses.json'))
save_calibration(truth)
feeder = Feeder(sys.argv[1], pose=47)
feeder.start()


def found():
    time.sleep(4)
    return sum(bool(req('GET', '/sink/getResult', {'SinkID': sink}).get('tags')) for _ in range(10))


def show(step):
    tuning = req('GET', '/apriltagSink/tuning', {'sinkId': sink})
    keys = ('quadDecimate', 'hullQuad', 'polish', 'smallTagRescue', 'mode', 'pipelineDepth', 'levels')
    tuning = {k.lower(): v for k, v in tuning.items()}
    print(step, {k: tuning.get(k.lower()) for k in keys}, 'found in', found(), 'of 10')


source = int(req('POST', '/cameraSource/create', {'name': 'simcam'}, {'Name': 'simcam', 'Path': DEVICE}))
req('PATCH', '/cameraSource/%d/mode' % source, None, {'Width': 1280, 'Height': 720, 'Fps': 30, 'PixelFormat': 5, 'IsNative': False})
time.sleep(2)
sink = make_sink('persist', {'quadDecimate': 2}, source, truth)
try:
    show('default     ')
    req('PATCH', '/apriltagSink/backend', {'sinkId': sink, 'backend': 'APRILTAG_BACKEND_VULKAN', 'hullQuad': 'true', 'polish': 'true', 'smallTagRescue': 'true'})
    show('options on  ')
    subprocess.check_call(['sudo', 'systemctl', 'restart', 'lumenvision'])
    time.sleep(12)
    show('after restart')
    req('PATCH', '/apriltagSink/backend', {'sinkId': sink, 'backend': 'APRILTAG_BACKEND_VULKAN', 'hullQuad': 'false'})
    show('hull off    ')
finally:
    req('DELETE', '/sink/delete', {'SinkID': sink})
    req('DELETE', '/source/delete', {'SourceID': source})
    feeder.stop = True

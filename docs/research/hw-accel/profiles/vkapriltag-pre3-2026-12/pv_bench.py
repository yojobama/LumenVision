#!/usr/bin/env python3
"""PhotonVision on the virtual camera, run on the Pi beside simcam.py and sysmon.py, with PhotonVision already running.

    python3 pv_bench.py setup FRAMES_DIR                 take the virtual camera, AprilTag 3D + multi-tag pipeline, import the intrinsics
    python3 pv_bench.py pose FRAMES_DIR OUT.jsonl NAME:key=value,...   every pose: the published results
    python3 pv_bench.py cost FRAMES_DIR OUT.jsonl NAME:key=value,...   60 s per timing scene: CPU, latency

Keys are pipeline settings (decimate, refineEdges, decisionMargin, ...). simcam.py must be feeding the camera for `setup`;
`pose` and `cost` start their own feeder.
"""
import json
import os
import subprocess
import sys
import time
import urllib.request

import msgpack
import websocket

from simcam import Feeder

HOST = '127.0.0.1:5800'
HERE = os.path.dirname(os.path.abspath(__file__))
SETTLE, SAMPLE = 1.0, 1.5
COST_WARMUP, COST_SECONDS = 15, 60
COST_SCENES = ('two-tags', 'crowd')


def post(path, body):
    request = urllib.request.Request('http://%s%s' % (HOST, path), data=json.dumps(body).encode(), method='POST', headers={'Content-Type': 'application/json'})
    with urllib.request.urlopen(request, timeout=30) as response:
        return response.read().decode()[:300]


def messages(ws, seconds):
    end = time.time() + seconds
    ws.settimeout(0.5)
    while time.time() < end:
        try:
            data = ws.recv()
        except Exception:
            continue
        if isinstance(data, bytes):
            yield msgpack.unpackb(data, raw=False, strict_map_key=False)


def connect():
    return websocket.create_connection('ws://%s/websocket_data' % HOST, timeout=10)


def first(key, seconds=6):
    ws = connect()
    try:
        for message in messages(ws, seconds):
            if message.get(key):
                return message[key]
    finally:
        ws.close()
    raise RuntimeError('no %s from PhotonVision' % key)


def change(ws, uid, **settings):
    for key, value in settings.items():
        ws.send_binary(msgpack.packb({'changePipelineSetting': {'cameraUniqueName': uid, key: value}}, use_bin_type=True))
        time.sleep(0.2)


def camera():
    return next(c for c in first('cameraSettings') if 'SimCam' in json.dumps(c.get('matchedCameraInfo', c), default=repr))


def setup(truth):
    try:
        settings = camera()  # already taken
    except StopIteration:
        connected = first('visionSourceManager')['allConnectedCameras']
        info = next(c for c in connected if c.get('PVUsbCameraInfo', {}).get('name') == 'SimCam')
        print('assign', post('/api/utils/assignUnmatchedCamera', {'cameraInfo': info}))
        time.sleep(8)
        settings = camera()
    uid = settings['uniqueName']
    modes = settings['videoFormatList']
    modes = list(modes.items()) if isinstance(modes, dict) else list(enumerate(modes))
    index = next(int(i) for i, m in modes if m['width'] == truth['width'] and m['height'] == truth['height'])
    ws = connect()
    ws.send_binary(msgpack.packb({'pipelineType': 2, 'cameraUniqueName': uid}, use_bin_type=True))
    time.sleep(3)
    change(ws, uid, cameraVideoModeIndex=index)
    time.sleep(3)
    mat = lambda rows, cols, data: {'rows': rows, 'cols': cols, 'type': 6, 'data': data}
    calibration = {'resolution': {'width': truth['width'], 'height': truth['height']},
                   'cameraIntrinsics': mat(3, 3, [truth['fx'], 0, truth['cx'], 0, truth['fy'], truth['cy'], 0, 0, 1]),
                   'distCoeffs': mat(1, 8, [0] * 8), 'calobjectWarp': [0, 0], 'observations': [], 'calobjectSize': {'width': 10, 'height': 10},
                   'calobjectSpacing': 0.025, 'lensmodel': 'LENSMODEL_OPENCV'}
    print('calibration', post('/api/calibration/importFromData', {'cameraUniqueName': uid, 'calibration': calibration}))
    time.sleep(3)
    change(ws, uid, solvePNPEnabled=True, doMultiTarget=True, doSingleTargetAlways=True)
    time.sleep(3)
    ws.close()
    print(json.dumps(camera().get('currentPipelineSettings'), default=repr))


def results(ws, seconds):
    for message in messages(ws, seconds):
        for value in (message.get('updatePipelineResult') or {}).values():
            yield value


def main():
    mode, frames_dir = sys.argv[1], sys.argv[2]
    truth = json.load(open(os.path.join(frames_dir, 'poses.json')))
    if mode == 'setup':
        setup(truth)
        return
    out_path, configs = sys.argv[3], sys.argv[4:]
    feeder = Feeder(frames_dir, truth['width'], truth['height'], truth['poses'][0]['index'], fps=truth.get('fps', 30))
    feeder.start()
    time.sleep(3)
    uid = camera()['uniqueName']
    with open(out_path, 'a') as out:
        for config in configs:
            name, _, text = config.partition(':')
            control = connect()
            change(control, uid, **{k: json.loads(v) for k, v in (kv.split('=', 1) for kv in text.split(',') if kv)})
            control.close()
            time.sleep(3)
            print(name, flush=True)
            if mode == 'pose':
                for pose in truth['poses']:
                    if pose['group'] in COST_SCENES:
                        continue
                    feeder.show(pose['index'])
                    time.sleep(SETTLE)
                    ws = connect()  # a fresh socket: nothing queued from the previous pose
                    samples = list(results(ws, SAMPLE))
                    ws.close()
                    out.write(json.dumps({'config': name, 'pose': pose['index'], 'samples': samples}, default=repr) + '\n')
            else:
                for scene in (p for p in truth['poses'] if p['group'] in COST_SCENES):
                    feeder.show(scene['index'])
                    time.sleep(COST_WARMUP)
                    monitor = subprocess.Popen(['python3', os.path.join(HERE, 'sysmon.py'), 'photonvision-v', str(COST_SECONDS), '/tmp/sysmon.json'])
                    ws = connect()
                    got = list(results(ws, COST_SECONDS + 2))
                    ws.close()
                    monitor.wait()
                    latency = sorted(r['latency'] for r in got)
                    out.write(json.dumps({'config': name, 'scene': scene['group'], 'fps': sum(r['fps'] for r in got) / len(got),
                                          'latency_mean': sum(latency) / len(latency), 'latency_p95': latency[int(len(latency) * 0.95)],
                                          'tags': sum(len(r['targets']) for r in got) / len(got), 'board': json.load(open('/tmp/sysmon.json'))}) + '\n')
                out.flush()
    feeder.stop = True


if __name__ == '__main__':
    main()

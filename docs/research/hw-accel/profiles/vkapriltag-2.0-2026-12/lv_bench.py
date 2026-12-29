#!/usr/bin/env python3
"""LumenVision on the virtual camera, run on the Pi (the service must be running, sysmon.py beside this file).

    python3 lv_bench.py pose FRAMES_DIR OUT.jsonl CONFIG...    every pose of poses.json: the published results, for accuracy
    python3 lv_bench.py cost FRAMES_DIR OUT.jsonl CONFIG...    60 s on one scene each: CPU, GPU, latency

CONFIG is NAME:key=value,key=value with the query parameters of createWithBackend (backend defaults to Vulkan).
Sinks and the source it creates are removed afterwards.
"""
import json
import os
import subprocess
import sys
import time
import urllib.parse
import urllib.request

from simcam import DEVICE, Feeder

API = 'http://127.0.0.1:5800/api'
HERE = os.path.dirname(os.path.abspath(__file__))
SETTLE, SAMPLE = 1.0, 1.5
COST_WARMUP, COST_SECONDS = 15, 60
COST_SCENES = ('two-tags', 'crowd')


def req(method, path, params=None, body=None):
    url = API + path + ('?' + urllib.parse.urlencode(params) if params else '')
    data = json.dumps(body).encode() if body is not None else None
    request = urllib.request.Request(url, data=data, method=method, headers={'Content-Type': 'application/json'} if data else {})
    with urllib.request.urlopen(request, timeout=30) as response:
        text = response.read()
    try:
        return json.loads(text) if text else None
    except ValueError:
        return text.decode(errors='replace')


def save_calibration(truth):
    """A camera sink takes its intrinsics from the camera's saved calibration, so save one (there is no import API) and restart."""
    result = {k: truth[j] for k, j in (('fx', 'fx'), ('fy', 'fy'), ('cx', 'cx'), ('cy', 'cy'), ('imageWidth', 'width'), ('imageHeight', 'height'))}
    with open('/tmp/calibrations.json', 'w') as f:
        json.dump([{'CameraPath': DEVICE, 'Result': result | {'rms': 0.1, 'distCoeffs': []}, 'CalibratedAtUnixMs': 1}], f)
    subprocess.check_call(['sudo', 'cp', '/tmp/calibrations.json', '/opt/lumenvision/calibrations.json'])
    subprocess.check_call(['sudo', 'systemctl', 'restart', 'lumenvision'])
    time.sleep(8)


def check_posed(req_sink):
    """Fail loudly if the tags come without poses: the runs would measure the wrong work."""
    tags = req('GET', '/sink/getResult', {'SinkID': req_sink}).get('tags', [])
    assert tags and all('pose' in t for t in tags), 'tags without poses: %s' % tags[:1]


def make_sink(name, params, source, truth):
    query = {'name': name, 'tagSize': truth['tagSize'], 'backend': 'APRILTAG_BACKEND_VULKAN', 'frameWidth': truth['width'],
             'frameHeight': truth['height'], 'quadDecimate': 1}
    query.update(params)
    sink = int(req('POST', '/apriltagSink/createWithBackend', query))
    loaded = req('POST', '/apriltagSink/fieldLayoutBundled', {'sinkId': sink, 'layout': '2026-rebuilt-welded'})
    assert loaded and loaded > 0, 'field layout not loaded'
    req('PATCH', '/sink/bind', {'SinkID': sink, 'SourceID': source})
    req('PATCH', '/sink/toggle', {'SinkID': sink, 'Enabled': 'true'})
    return sink


def main():
    mode, frames_dir, out_path, configs = sys.argv[1], sys.argv[2], sys.argv[3], sys.argv[4:]
    truth = json.load(open(os.path.join(frames_dir, 'poses.json')))
    save_calibration(truth)
    feeder = Feeder(frames_dir, truth['width'], truth['height'], truth['poses'][0]['index'], fps=truth.get('fps', 30))
    feeder.start()
    source = None
    try:
        source = int(req('POST', '/cameraSource/create', {'name': 'simcam'}, {'Name': 'simcam', 'Path': DEVICE}))
        req('PATCH', '/cameraSource/%d/mode' % source, None, {'Width': truth['width'], 'Height': truth['height'], 'Fps': truth.get('fps', 30), 'PixelFormat': 5, 'IsNative': False})
        time.sleep(2)
        with open(out_path, 'a') as out:
            for config in configs:
                name, _, text = config.partition(':')
                params = dict(kv.split('=', 1) for kv in text.split(',') if kv)
                sink = make_sink('bench-' + name, params, source, truth)
                try:
                    time.sleep(3)
                    tuning = req('GET', '/apriltagSink/tuning', {'sinkId': sink})
                    backend = req('GET', '/apriltagSink/backend', {'sinkId': sink})
                    print(name, backend, flush=True)
                    feeder.show(next(p['index'] for p in truth['poses'] if p['group'] == 'two-tags'))  # a scene every frames folder has
                    time.sleep(2)
                    check_posed(sink)
                    if mode == 'pose':
                        for pose in truth['poses']:
                            if pose['group'] in COST_SCENES:
                                continue
                            feeder.show(pose['index'])
                            time.sleep(SETTLE)
                            samples, end = [], time.time() + SAMPLE
                            while time.time() < end:
                                samples.append(req('GET', '/sink/getResult', {'SinkID': sink}))
                                time.sleep(0.05)
                            for s in samples:
                                s.pop('calibration', None)
                            out.write(json.dumps({'config': name, 'pose': pose['index'], 'samples': samples}) + '\n')
                    else:
                        for scene in (p for p in truth['poses'] if p['group'] in COST_SCENES):
                            feeder.show(scene['index'])
                            time.sleep(COST_WARMUP)
                            req('POST', '/profile/reset')
                            monitor = subprocess.Popen(['python3', os.path.join(HERE, 'sysmon.py'), 'lumenvision/Server', str(COST_SECONDS), '/tmp/sysmon.json'])
                            seen = []
                            while monitor.poll() is None:
                                seen.append(len(req('GET', '/sink/getResult', {'SinkID': sink}).get('tags', [])))
                                time.sleep(1)
                            stages = {s['Stage']: s for n in req('GET', '/profile') if n['Name'] == 'bench-' + name for s in n['Stages']}
                            out.write(json.dumps({'config': name, 'scene': scene['group'], 'backend': backend, 'tuning': tuning, 'stages': stages,
                                                  'board': json.load(open('/tmp/sysmon.json')), 'tags': sum(seen) / len(seen)}) + '\n')
                            out.flush()
                finally:
                    req('DELETE', '/sink/delete', {'SinkID': sink})
                    out.flush()
    finally:
        if source is not None:
            req('DELETE', '/source/delete', {'SourceID': source})
        feeder.stop = True


if __name__ == '__main__':
    main()

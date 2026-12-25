#!/usr/bin/env python3
"""LumenVision object detection on the virtual camera: python3 lv_od.py FRAMES_DIR MODEL.rknn OUT.jsonl (run on the Pi, service running)."""
import json
import subprocess
import sys
import time
import uuid
import urllib.request

from lv_bench import API, COST_SECONDS, COST_WARMUP, HERE, req
from simcam import DEVICE, Feeder


def upload(model_path):
    boundary = uuid.uuid4().hex
    body = b''
    for key, value in {'name': 'bench-yolov8n', 'variant': 0, 'inputSize': 640, 'confThreshold': 0.25, 'nmsThreshold': 0.45}.items():
        body += ('--%s\r\nContent-Disposition: form-data; name="%s"\r\n\r\n%s\r\n' % (boundary, key, value)).encode()
    body += ('--%s\r\nContent-Disposition: form-data; name="model"; filename="yolov8nCOCO.rknn"\r\nContent-Type: application/octet-stream\r\n\r\n' % boundary).encode()
    body += open(model_path, 'rb').read() + ('\r\n--%s--\r\n' % boundary).encode()
    request = urllib.request.Request(API + '/model/upload', data=body, headers={'Content-Type': 'multipart/form-data; boundary=' + boundary})
    with urllib.request.urlopen(request, timeout=60) as response:
        return int(response.read())


def main():
    frames_dir, model_path, out_path = sys.argv[1:]
    truth = json.load(open(frames_dir + '/poses.json'))
    feeder = Feeder(frames_dir)
    feeder.start()
    model = source = sink = None
    try:
        model = upload(model_path)
        source = int(req('POST', '/cameraSource/create', {'name': 'simcam'}, {'Name': 'simcam', 'Path': DEVICE}))
        req('PATCH', '/cameraSource/%d/mode' % source, None, {'Width': truth['width'], 'Height': truth['height'], 'Fps': 30, 'PixelFormat': 5, 'IsNative': False})
        time.sleep(2)
        sink = int(req('POST', '/objectDetectionSink/create', {'name': 'bench-npu', 'modelId': model}))
        req('PATCH', '/sink/bind', {'SinkID': sink, 'SourceID': source})
        req('PATCH', '/sink/toggle', {'SinkID': sink, 'Enabled': 'true'})
        time.sleep(COST_WARMUP)
        req('POST', '/profile/reset')
        monitor = subprocess.Popen(['python3', HERE + '/sysmon.py', 'lumenvision/Server', str(COST_SECONDS), '/tmp/sysmon.json'])
        counts = []
        while monitor.poll() is None:
            result = req('GET', '/sink/getResult', {'SinkID': sink})
            counts.append(len(result) if isinstance(result, list) else len(result.get('detections', [])))
            time.sleep(1)
        stages = {s['Stage']: s for n in req('GET', '/profile') if n['Name'] == 'bench-npu' for s in n['Stages']}
        with open(out_path, 'a') as out:
            out.write(json.dumps({'stages': stages, 'detections': sum(counts) / len(counts), 'result': req('GET', '/sink/getResult', {'SinkID': sink}),
                                  'board': json.load(open('/tmp/sysmon.json'))}) + '\n')
    finally:
        for path, params in (('/sink/delete', {'SinkID': sink}), ('/source/delete', {'SourceID': source}), ('/model/delete', {'id': model})):
            if list(params.values())[0] is not None:
                req('DELETE', path, params)
        feeder.stop = True


if __name__ == '__main__':
    main()

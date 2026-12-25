#!/usr/bin/env python3
"""PhotonVision's other two runs: python3 pv_more.py wide|od FRAMES_DIR OUT.jsonl (run on the Pi; starts and stops PhotonVision itself).

wide: the AprilTag pipeline on a 2560x720 frame at 60 fps, decimation 2 and 1. od: the object detection pipeline with the bundled COCO model.
PhotonVision is started while the virtual camera already has its format, because it lists a camera's modes when it connects.
"""
import json
import os
import subprocess
import sys
import time

import msgpack

from pv_bench import COST_SECONDS, COST_WARMUP, HERE, camera, change, connect, results, setup
from simcam import Feeder

JAVA = '../jre/bin/java -jar photonvision-v2026.3.4-linuxarm64.jar -n'


def measure(out_path, name):
    time.sleep(COST_WARMUP)
    monitor = subprocess.Popen(['python3', os.path.join(HERE, 'sysmon.py'), 'photonvision-v', str(COST_SECONDS), '/tmp/sysmon.json'])
    ws = connect()
    got = list(results(ws, COST_SECONDS + 2))
    ws.close()
    monitor.wait()
    latency = sorted(r['latency'] for r in got)
    with open(out_path, 'a') as out:
        out.write(json.dumps({'config': name, 'fps': sum(r['fps'] for r in got) / len(got), 'latency_mean': sum(latency) / len(latency),
                              'latency_p95': latency[int(len(latency) * 0.95)], 'targets': sum(len(r['targets']) for r in got) / len(got),
                              'board': json.load(open('/tmp/sysmon.json'))}) + '\n')


def main():
    mode, frames_dir, out_path = sys.argv[1:]
    truth = json.load(open(os.path.join(frames_dir, 'poses.json')))
    feeder = Feeder(frames_dir, truth['width'], truth['height'], fps=truth.get('fps', 30))
    feeder.start()
    time.sleep(2)
    with open('pv.log', 'w') as log:
        subprocess.Popen(['sudo', 'nice', '-n', '-10', 'sudo', '-u', 'lumen', '--', 'taskset', '-c', '4-7'] + JAVA.split(),
                         cwd=os.path.join(HERE, 'pv'), stdout=log, stderr=log)
    try:
        time.sleep(40)
        if mode == 'wide':
            setup(truth)
            uid = camera()['uniqueName']
            for decimate in (2, 1):
                ws = connect()
                change(ws, uid, decimate=decimate)
                ws.close()
                measure(out_path, 'pv-wide-dec%d' % decimate)
        else:
            settings = camera()
            uid = settings['uniqueName']
            modes = settings['videoFormatList']
            modes = list(modes.items()) if isinstance(modes, dict) else list(enumerate(modes))
            index = next(int(i) for i, m in modes if m['width'] == truth['width'] and m['height'] == truth['height'])
            ws = connect()
            ws.send_binary(msgpack.packb({'pipelineType': 4, 'cameraUniqueName': uid}, use_bin_type=True))
            time.sleep(3)
            change(ws, uid, cameraVideoModeIndex=index)
            time.sleep(3)
            change(ws, uid, model=json.load(open(os.path.join(HERE, 'pv_model.json'))), confidence=0.25, nms=0.45)
            time.sleep(3)
            ws.close()
            print(json.dumps(camera().get('currentPipelineSettings'), default=repr)[:600])
            measure(out_path, 'pv-od')
    finally:
        pids = subprocess.run(['pgrep', '-f', '^' + JAVA.replace('.', r'\.')], capture_output=True, text=True).stdout.split()
        if pids:
            subprocess.call(['sudo', 'kill'] + pids)
        time.sleep(5)


if __name__ == '__main__':
    main()

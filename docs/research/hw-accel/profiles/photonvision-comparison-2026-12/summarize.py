#!/usr/bin/env python3
"""Averages the runs of the December 2026 LumenVision / PhotonVision comparison and prints the tables.
Usage: summarize.py [DIR]   DIR holds lv-runs.jsonl, lv-full-runs.jsonl, lv-npu-runs.jsonl, pv-runs.jsonl, pv-full-runs.jsonl, pv-od-runs.jsonl.
Frame rate: PhotonVision's own reported fps (its result stream to the web UI is throttled to about 12 messages a second, so the delivered count is not the rate);
LumenVision's from the detector's stage timer interval. Latency: each system's own capture-to-publish frame age (mean / p95)."""
import json, os, sys, statistics as st, collections

d = sys.argv[1] if len(sys.argv) > 1 else os.path.dirname(os.path.abspath(__file__))


def lines(name):
    p = os.path.join(d, name)
    return [json.loads(l) for l in open(p) if l.startswith('{')] if os.path.exists(p) else []


def mean(v):
    v = [x for x in v if x is not None]
    return st.mean(v) if v else None


def f(v, n=2):
    return '-' if v is None else '%.*f' % (n, v)


def lv_rows(name, labels, title):
    rs = collections.defaultdict(list)
    for r in lines(name):
        rs[r['label']].append(r)
    print('\n## ' + title)
    print('system | runs | frame rate fps | frame age ms (mean / p95) | detect ms | process cores | RSS MB | GPU %')
    for label, text in labels:
        g = rs.get(label)
        if not g:
            continue
        age = [r.get('lenovo-vk age') for r in g if r.get('lenovo-vk age')]
        det = [r.get('lenovo-vk detect') for r in g if r.get('lenovo-vk detect')]
        iv = [r.get('lenovo-vk interval') for r in g if r.get('lenovo-vk interval')]
        print('%s | %d | %s | %s / %s | %s | %s | %s | %s' % (
            text, len(g), f(1000 / mean([i[0] for i in iv]), 1) if iv else '-',
            f(mean([a[0] for a in age]), 1), f(mean([a[1] for a in age]), 1), f(mean([x[0] for x in det]), 1),
            f(mean([r['service_cores'] for r in g])), f(mean([r['rss_mb'] for r in g]), 0), f(mean([r['gpu_load'] for r in g]), 0)))


def pv_rows(name, title, key):
    rs = collections.defaultdict(list)
    for r in lines(name):
        rs[r['settings'].get(key) if key else 0].append(r)
    for k, g in sorted(rs.items(), key=lambda kv: str(kv[0])):
        print('PhotonVision v2026.3.4 (CPU, 4 threads) | %s | %d | %s | %s / %s | - | %s | %s | %s' % (
            ('decimation %s' % k) if key else 'COCO', len(g), f(mean([r['reported_fps'] for r in g]), 1),
            f(mean([r['latency_ms']['mean'] for r in g]), 1), f(mean([r['latency_ms']['p95'] for r in g]), 1),
            f(mean([r['board']['process_cores'] for r in g])), f(mean([r['board']['rss_mb'] for r in g]), 0), f(mean([r['board'].get('gpu_load_pct') for r in g]), 0)))


lv_rows('lv-runs.jsonl', [('vk-default-dec2', 'LumenVision Vulkan, shipped defaults, decimation 2'), ('vk-default-dec1-dec1', 'LumenVision Vulkan, shipped defaults, decimation 1'),
                          ('vk-tuned-dec2', 'LumenVision Vulkan, ultrafast refine + margin 4, decimation 2'), ('vk-tuned-dec1-dec1', 'LumenVision Vulkan, ultrafast refine + margin 4, decimation 1'),
                          ('cpu4-dec2', 'LumenVision CPU (libapriltag, 4 threads), decimation 2'), ('cpu4-dec1-dec1', 'LumenVision CPU (libapriltag, 4 threads), decimation 1')],
        'AprilTag, Lenovo camera 1280x720@30, exposure 2 ms, no tag in view')
print('PhotonVision (the same scene):')
print('system | setting | runs | frame rate fps | latency ms (mean / p95) | detect ms | process cores | RSS MB | GPU %')
pv_rows('pv-runs.jsonl', '', 'decimate')
lv_rows('lv-full-runs.jsonl', [('full-vk-dec2', 'LumenVision Vulkan, decimation 2'), ('full-vk-dec1-dec1', 'LumenVision Vulkan, decimation 1'),
                               ('full-cpu4-dec2', 'LumenVision CPU 4 threads, decimation 2'), ('full-cpu4-dec1-dec1', 'LumenVision CPU 4 threads, decimation 1')],
        'AprilTag, stereo camera, whole 2560x720@60 frame')
print('PhotonVision (the same scene):')
print('system | setting | runs | frame rate fps | latency ms (mean / p95) | detect ms | process cores | RSS MB | GPU %')
pv_rows('pv-full-runs.jsonl', '', 'decimate')

print('\n## Object detection, YOLOv8n COCO (the same .rknn), Lenovo camera 1280x720@30')
print('system | runs | frame rate fps | frame age ms (mean / p95) | process cores | RSS MB | NPU %')
npu = lines('lv-npu-runs.jsonl')
if npu:
    s = [r['stages_mean_p95_ms'] for r in npu]
    print('LumenVision | %d | %s | %s / %s | %s | %s | %s' % (len(npu), f(1000 / mean([x['interval'][0] for x in s]), 1), f(mean([x['age'][0] for x in s]), 1), f(mean([x['age'][1] for x in s]), 1),
          f(mean([r['board']['process_cores'] for r in npu])), f(mean([r['board']['rss_mb'] for r in npu]), 0), f(mean([r['board']['npu_load_pct'] for r in npu]), 1)))
pv = lines('pv-od-runs.jsonl')
if pv:
    print('PhotonVision v2026.3.4 | %d | %s | %s / %s | %s | %s | %s' % (len(pv), f(mean([r['reported_fps'] for r in pv]), 1), f(mean([r['latency_ms']['mean'] for r in pv]), 1), f(mean([r['latency_ms']['p95'] for r in pv]), 1),
          f(mean([r['board']['process_cores'] for r in pv])), f(mean([r['board']['rss_mb'] for r in pv]), 0), f(mean([r['board']['npu_load_pct'] for r in pv]), 1)))

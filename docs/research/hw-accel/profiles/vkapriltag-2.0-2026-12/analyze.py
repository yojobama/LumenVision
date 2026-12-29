#!/usr/bin/env python3
"""Pose accuracy from the pose sweeps: python analyze.py lv-pose.jsonl pv-pose.jsonl   (run beside poses.json)

Every program's pose is converted to one frame and compared with the rendered truth. A pose's samples are reduced to their median first,
so that every pose counts once. Frames: "optical" is OpenCV's (x right, y down, z forward); the field and WPILib camera axes are x forward,
y left, z up, and a tag's own x comes out of its face.
"""
import collections
import json
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
TRUTH = json.load(open(os.path.join(HERE, 'poses.json')))
LAYOUT = json.load(open(os.path.join(HERE, '../../../../../field-layouts/2026-rebuilt-welded.json')))
# optical axes written in WPILib camera axes, as columns
OPTICAL = np.array([[0, 0, 1], [-1, 0, 0], [0, -1, 0]], float)
# libapriltag's tag axes (x right, y down, z into the face) written in the WPILib tag axes
APRILTAG = np.array([[0, 0, -1], [1, 0, 0], [0, -1, 0]], float)
FLIP_DEGREES = 20


def quaternion(w, x, y, z):
    n = np.sqrt(w * w + x * x + y * y + z * z)
    w, x, y, z = w / n, x / n, y / n, z / n
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                     [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                     [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


TAG_ROTATION = {t['ID']: quaternion(*(t['pose']['rotation']['quaternion'][k] for k in 'WXYZ')) for t in LAYOUT['tags']}


def angle(a, b):
    return float(np.degrees(np.arccos(np.clip((np.trace(a.T @ b) - 1) / 2, -1, 1))))


def parse(sample):
    """-> {id: (t optical, R of the WPILib tag frame in optical axes, ambiguity)}, (camera position, rotation) on the field or None"""
    tags, camera = {}, None
    if 'targets' in sample:  # PhotonVision
        for target in sample['targets']:
            p = target['pose']
            t = OPTICAL.T @ np.array([p['x'], p['y'], p['z']])
            tags[target['fiducialId']] = (t, OPTICAL.T @ quaternion(p['qw'], p['qx'], p['qy'], p['qz']), target['ambiguity'])
        multi = sample.get('multitagResult')
        if multi:
            p = multi['bestTransform']
            camera = (np.array([p['x'], p['y'], p['z']]), quaternion(p['qw'], p['qx'], p['qy'], p['qz']))
    else:  # LumenVision
        for tag in sample.get('tags', []):
            pose = tag.get('pose')
            if pose is None:
                raise SystemExit('a tag without a pose: that run had no calibration')
            r = np.array(pose['R'], float).reshape(3, 3)
            t = np.array(pose['t'] if 't' in pose else [pose['x'], pose['y'], pose['z']], float).reshape(3)
            tags[tag['id']] = (t, r @ APRILTAG.T, tag.get('poseAmbiguity', 0.0))
        multi = sample.get('multiTag')
        if multi:
            camera = (np.array([multi['x'], multi['y'], multi['z']]), np.array(multi['R'], float).reshape(3, 3))
    return tags, camera


def analyse(path):
    poses = {p['index']: p for p in TRUTH['poses']}
    rows = collections.defaultdict(list)  # config -> one row per (pose, tag) and per multi-tag solve
    for line in open(path):
        record = json.loads(line)
        pose, parsed = poses[record['pose']], [parse(s) for s in record['samples']]
        for key, truth in pose['tags'].items():
            tag_id = int(key)
            camera_to_optical = np.array(pose['camera']['R']) @ OPTICAL  # optical axes on the field
            true_r = camera_to_optical.T @ TAG_ROTATION[tag_id]
            seen = [tags[tag_id] for tags, _ in parsed if tag_id in tags]
            row = {'group': pose['group'], 'distance': pose['distance'], 'angle': pose['angle'], 'rate': len(seen) / len(parsed)}
            if seen:
                row['t'] = float(np.median([np.linalg.norm(t - np.array(truth['t'])) for t, _, _ in seen]))
                row['r'] = float(np.median([angle(r, true_r) for _, r, _ in seen]))
                row['flip'] = float(np.mean([angle(r, true_r) > FLIP_DEGREES for _, r, _ in seen]))
            rows[record['config']].append(row)
        if len(pose['tags']) > 1:
            cameras = [c for _, c in parsed if c is not None]
            row = {'group': 'multitag-solve', 'distance': pose['distance'], 'angle': pose['angle'], 'rate': len(cameras) / len(parsed)}
            if cameras:
                row['t'] = float(np.median([np.linalg.norm(t - np.array(pose['camera']['t'])) for t, _ in cameras]))
                row['r'] = float(np.median([angle(r, np.array(pose['camera']['R'])) for _, r in cameras]))
                row['flip'] = float(np.mean([angle(r, np.array(pose['camera']['R'])) > FLIP_DEGREES for _, r in cameras]))
            rows[record['config']].append(row)
    return rows


def summary(rows):
    found = [r for r in rows if 't' in r]
    text = '%3d cases  detected %5.1f%%' % (len(rows), 100 * np.mean([r['rate'] for r in rows]))
    if found:
        t, r = [100 * x['t'] for x in found], [x['r'] for x in found]
        text += '  position cm median %6.2f p95 %7.2f  rotation deg median %5.2f p95 %6.2f  flipped %4.1f%%' % (
            np.median(t), np.percentile(t, 95), np.median(r), np.percentile(r, 95), 100 * np.mean([x['flip'] for x in found]))
    return text


def main():
    for path in sys.argv[1:]:
        for config, rows in analyse(path).items():
            for group in dict.fromkeys(r['group'] for r in rows):
                print('%-16s %-15s %s' % (config, group, summary([r for r in rows if r['group'] == group])))
            single = [r for r in rows if r['group'] == 'single']
            for field in ('distance', 'angle'):
                for value in sorted({r[field] for r in single}):
                    print('%-16s single %s %-4s %s' % (config, field, value, summary([r for r in single if r[field] == value])))


if __name__ == '__main__':
    main()

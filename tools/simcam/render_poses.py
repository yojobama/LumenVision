#!/usr/bin/env python3
"""Renders still camera views of WPILib field tags with exactly known poses, for measuring pose accuracy.

    python render_poses.py --layout ../../field-layouts/2026-rebuilt-welded.json --out ../../out/sim/poses

Writes <out>/pNNN_K.jpg (several noise realisations K of each pose N) and <out>/poses.json with the ground truth. The camera is an
ideal pinhole without distortion, with OpenCV's pixel convention (the centre of pixel (0,0) is at (0,0)), as a calibration would give.
Each pixel is the average of a 4x4 grid of samples mapped exactly onto the tag, so edges carry no resampling bias.
"""
import argparse
import json
import math
import os

import cv2
import numpy as np

from render_field import TAG_SIZE_M, load_layout, marker_image, robot_to_optical

WIDTH, HEIGHT, FOCAL = 1280, 720, 900.0
SUPERSAMPLE = 4
NOISE_COPIES = 6
HALF = TAG_SIZE_M / 2
K = np.array([[FOCAL, 0, WIDTH / 2], [0, FOCAL, HEIGHT / 2], [0, 0, 1.0]])
# the tag's cells including the one-cell white quiet zone: 10 x 10, one pixel per cell
CELLS = 10


def sprite(tag_id):
    image, _ = marker_image(tag_id, cell=1)
    assert image.shape == (CELLS, CELLS)
    return image


def cell_to_field(tag):
    """(origin, column axis, row axis) in the field: a sprite point (u, v) in cells is at origin + u * column + v * row."""
    pos, rot = tag
    size = TAG_SIZE_M / 8  # the black border square is 8 cells
    right, up = rot @ np.array([0.0, 1.0, 0.0]), rot @ np.array([0.0, 0.0, 1.0])  # viewer's right is the tag's +y
    origin = pos - right * (CELLS / 2) * size + up * (CELLS / 2) * size
    return origin, right * size, -up * size


def project(points_field, cam, R):
    pc = (np.asarray(points_field) - cam) @ R  # optical coordinates
    px = pc @ K.T
    return px[:, :2] / px[:, 2:3], pc


def draw_tag(frame, tag_id, tag, cam, R, cover_corner):
    origin, col, row = cell_to_field(tag)
    # homography from sprite cells to pixels
    M = K @ R.T @ np.column_stack([col, row, origin - cam])
    corners, _ = project([origin, origin + CELLS * col, origin + CELLS * (col + row), origin + CELLS * row], cam, R)
    x0, y0 = np.floor(corners.min(0)).astype(int) - 1
    x1, y1 = np.ceil(corners.max(0)).astype(int) + 2
    x0, y0, x1, y1 = max(x0, 0), max(y0, 0), min(x1, WIDTH), min(y1, HEIGHT)
    if x1 <= x0 or y1 <= y0:
        return
    offsets = (np.arange(SUPERSAMPLE) + 0.5) / SUPERSAMPLE - 0.5
    xs = (np.arange(x0, x1)[:, None] + offsets).ravel()
    ys = (np.arange(y0, y1)[:, None] + offsets).ravel()
    gx, gy = np.meshgrid(xs, ys)
    Mi = np.linalg.inv(M)
    w = Mi[2, 0] * gx + Mi[2, 1] * gy + Mi[2, 2]
    u = (Mi[0, 0] * gx + Mi[0, 1] * gy + Mi[0, 2]) / w
    v = (Mi[1, 0] * gx + Mi[1, 1] * gy + Mi[1, 2]) / w
    inside = (u >= 0) & (u < CELLS) & (v >= 0) & (v < CELLS)
    img = sprite(tag_id)
    under = np.repeat(np.repeat(frame[y0:y1, x0:x1], SUPERSAMPLE, 0), SUPERSAMPLE, 1).astype(np.float32)
    under[inside] = np.where(img[v[inside].astype(int), u[inside].astype(int)] > 127, 215.0, 30.0)
    if cover_corner:
        # a light object over the top-left corner: its leg is `cover_corner` of the black square's side
        under[inside & ((u - 1) + (v - 1) < cover_corner * 8)] = 180.0
    frame[y0:y1, x0:x1] = cv2.resize(under, (x1 - x0, y1 - y0), interpolation=cv2.INTER_AREA)


def view(tags, ids, distance, angle_deg, pan_deg):
    """A camera `distance` from the middle of the tags, `angle_deg` around them from head on, aimed `pan_deg` off them."""
    middle = np.mean([tags[i][0] for i in ids], axis=0)
    normal = tags[ids[0]][1] @ np.array([1.0, 0.0, 0.0])
    yaw = math.atan2(normal[1], normal[0]) + math.radians(angle_deg)
    cam = middle + distance * np.array([math.cos(yaw), math.sin(yaw), 0.0])
    cam[2] = middle[2] - 0.3
    look = middle - cam
    cam_yaw = math.atan2(look[1], look[0]) + math.radians(pan_deg)
    cam_pitch = math.atan2(look[2], math.hypot(look[0], look[1]))
    return cam, robot_to_optical(cam_yaw, cam_pitch)


def find_pair(tags):
    """The two closest tags that face the same way."""
    best = None
    for a in tags:
        for b in tags:
            if a >= b or np.dot(tags[a][1][:, 0], tags[b][1][:, 0]) < 0.99:
                continue
            d = np.linalg.norm(tags[a][0] - tags[b][0])
            if d > 0.2 and (best is None or d < best[0]):
                best = (d, a, b)
    return [best[1], best[2]]


def pose_list(tags):
    single, pair = [sorted(tags)[0]], find_pair(tags)
    pans = [0, 11, -13]
    poses = []

    def add(group, ids, distance, angle, **extra):
        poses.append(dict(group=group, ids=ids, distance=distance, angle=angle, pan=pans[len(poses) % 3], **extra))

    for d in (1, 2, 3, 4, 5):
        for a in (0, 20, 40, 60):
            add("single", single, d, a)
    for d in (1.5, 3.0, 4.5):
        for a in (0, 30, 50):
            add("multi", pair, d, a)
    for d in (2, 3, 4):
        for a in (0, 40):
            add("blur-noise", single, d, a, blur=1.2, noise=9)
    for d in (1.5, 2.5):
        for a in (0, 30):
            add("covered-corner", single, d, a, cover=0.4)
    for d in (6, 7, 8):
        for a in (0, 30):
            add("far", single, d, a)
    return poses


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--layout", required=True)
    ap.add_argument("--out", required=True)
    args = ap.parse_args()
    tags = load_layout(args.layout)
    os.makedirs(args.out, exist_ok=True)
    rng = np.random.default_rng(1)
    truth = []
    # scenes for timing rather than accuracy: two tags, and sixteen on a wall (ids from the layout, but not placed as the field has them)
    pair = find_pair(tags)
    wall = {i: (np.array([0.0, 0.3 * ((i - 1) % 4) - 0.45, 0.3 * ((i - 1) // 4) - 0.45]), np.eye(3)) for i in range(1, 17)}
    scenes = [dict(group="two-tags", ids=pair, distance=2.0, angle=20, pan=0), dict(group="crowd", ids=list(wall), distance=2.0, angle=15, pan=0)]
    # added after the scenes so that the numbers of the earlier poses stay: a cover small enough to leave the data bits readable
    mild = [dict(group="covered-border", ids=[sorted(tags)[0]], distance=d, angle=a, pan=0, cover=0.25) for d in (1.5, 2.5) for a in (0, 30)]
    everything = pose_list(tags) + scenes + mild
    for n, pose in enumerate(everything):
        layout = wall if pose["group"] == "crowd" else tags
        cam, R = view(layout, pose["ids"], pose["distance"], pose["angle"], pose["pan"])
        frame = np.full((HEIGHT, WIDTH), 90, np.float32)
        entry = dict(pose, index=n, tags={})
        for tag_id in pose["ids"]:
            pos, rot = layout[tag_id]
            draw_tag(frame, tag_id, layout[tag_id], cam, R, pose.get("cover", 0))
            half_right, half_up = rot @ np.array([0, HALF, 0]), rot @ np.array([0, 0, HALF])
            corners, _ = project([pos - half_right - half_up, pos + half_right - half_up, pos + half_right + half_up, pos - half_right + half_up], cam, R)
            entry["tags"][str(tag_id)] = {
                "t": ((pos - cam) @ R).tolist(),                                   # tag centre, optical frame
                "normal": (rot @ np.array([1.0, 0.0, 0.0]) @ R).tolist(),          # out of the tag's face, optical frame
                "corners": corners.tolist(),                                       # BL BR TR TL
            }
        # the camera in the field, WPILib axes: columns forward, left, up
        entry["camera"] = {"t": cam.tolist(), "R": np.column_stack([R[:, 2], -R[:, 0], -R[:, 1]]).tolist()}
        if pose.get("blur"):
            frame = cv2.GaussianBlur(frame, (0, 0), pose["blur"])
        for k in range(NOISE_COPIES):
            noisy = np.clip(frame + rng.normal(0, pose.get("noise", 2.0), frame.shape), 0, 255).astype(np.uint8)
            cv2.imwrite(os.path.join(args.out, f"p{n:03d}_{k}.jpg"), noisy, [cv2.IMWRITE_JPEG_QUALITY, 92])
        truth.append(entry)
    with open(os.path.join(args.out, "poses.json"), "w") as f:
        json.dump({"width": WIDTH, "height": HEIGHT, "fx": FOCAL, "fy": FOCAL, "cx": WIDTH / 2, "cy": HEIGHT / 2, "tagSize": TAG_SIZE_M,
                   "noiseCopies": NOISE_COPIES, "poses": truth}, f)
    print(f"wrote {len(truth)} poses to {args.out}")


if __name__ == "__main__":
    main()

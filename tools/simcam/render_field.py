#!/usr/bin/env python3
"""Render what a robot-mounted camera would see of a WPILib AprilTag field, from a scripted path.

Writes an mp4 (a LumenVision `VideoFile` source can play it) and a ground-truth CSV of the camera's pose in the field frame, so the
poses LumenVision publishes can be checked against what was rendered. No GPU, hardware or WPILib is needed: tags are warped into a
plain pinhole camera (no lens distortion), so the intrinsics below are exact.

    python render_field.py --layout ../../field-layouts/2026-rebuilt-welded.json --out ../../out/sim/field.mp4

The camera frame is WPILib's (x forward, y left, z up) for the path; the optical frame used for projection is X right, Y down, Z forward.
"""
import argparse
import csv
import json
import math
import sys

import cv2
import numpy as np

TAG_SIZE_M = 0.1651  # 6.5 in, the 2024 onward field tags
FAMILY = cv2.aruco.DICT_APRILTAG_36h11


def quat_to_matrix(w, x, y, z):
    n = math.sqrt(w * w + x * x + y * y + z * z)
    w, x, y, z = w / n, x / n, y / n, z / n
    return np.array([
        [1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
        [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
        [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)],
    ])


def load_layout(path):
    with open(path, encoding="utf-8") as f:
        data = json.load(f)
    tags = {}
    for t in data["tags"]:
        tr = t["pose"]["translation"]
        q = t["pose"]["rotation"]["quaternion"]
        tags[t["ID"]] = (np.array([tr["x"], tr["y"], tr["z"]]), quat_to_matrix(q["W"], q["X"], q["Y"], q["Z"]))
    return tags


def marker_image(tag_id, cell=40):
    """The tag with a one-cell white quiet zone, and the pixel corners of the black border inside it."""
    cells = 8  # 36h11 is a 6x6 payload inside a one-cell black border
    img = cv2.aruco.generateImageMarker(cv2.aruco.getPredefinedDictionary(FAMILY), tag_id, cells * cell)
    # OpenCV's aruco generator orients the 36h11 pattern a half turn from libapriltag's, whose first corner is the tag's bottom-left; turning the
    # sprite makes LumenCore (which pairs detections with the layout corners in libapriltag's order) see the tag the right way up
    img = cv2.rotate(img, cv2.ROTATE_180)
    pad = cell
    padded = cv2.copyMakeBorder(img, pad, pad, pad, pad, cv2.BORDER_CONSTANT, value=255)
    s = cells * cell
    corners = np.float32([[pad, pad], [pad + s, pad], [pad + s, pad + s], [pad, pad + s]])  # TL TR BR BL
    return padded, corners


def camera_pose(t, args, target):
    """An arc in front of `target` (position, rotation): the camera looks at the tag and sweeps +-arc degrees while closing in and backing off."""
    pos, rot = target
    normal = rot @ np.array([1.0, 0.0, 0.0])  # a tag's x axis points out of its face
    base_yaw = math.atan2(normal[1], normal[0])
    phase = t / args.seconds
    swing = math.radians(args.arc) * math.sin(2 * math.pi * phase)
    dist = args.min_dist + (args.max_dist - args.min_dist) * (0.5 - 0.5 * math.cos(2 * math.pi * phase))
    around = base_yaw + swing
    cam_xy = pos[:2] + dist * np.array([math.cos(around), math.sin(around)])
    cam = np.array([cam_xy[0], cam_xy[1], args.height])
    look = pos - cam
    yaw = math.atan2(look[1], look[0])
    pitch = math.atan2(look[2], math.hypot(look[0], look[1]))  # positive looks up
    return cam, yaw, pitch


def robot_to_optical(yaw, pitch):
    """Rotation taking optical-frame vectors to the field frame, for a camera at the given yaw and pitch (up positive)."""
    cy, sy, cp, sp = math.cos(yaw), math.sin(yaw), math.cos(pitch), math.sin(pitch)
    forward = np.array([cy * cp, sy * cp, sp])
    left = np.array([-sy, cy, 0.0])
    up = np.cross(forward, left)
    right = -left
    down = -up
    return np.column_stack([right, down, forward])


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--layout", required=True)
    ap.add_argument("--out", required=True, help="mp4 to write; <out>.csv gets the ground truth")
    ap.add_argument("--target", type=int, default=0, help="tag id the path circles (default: the first one with a neighbour)")
    ap.add_argument("--width", type=int, default=1280)
    ap.add_argument("--height-px", type=int, default=800)
    ap.add_argument("--fx", type=float, default=900.0)
    ap.add_argument("--fps", type=int, default=30)
    ap.add_argument("--seconds", type=float, default=20.0)
    ap.add_argument("--arc", type=float, default=35.0, help="degrees of sweep either side of the tag's normal")
    ap.add_argument("--min-dist", type=float, default=1.2)
    ap.add_argument("--max-dist", type=float, default=2.4)
    ap.add_argument("--height", type=float, default=0.8, help="camera height above the floor, metres")
    args = ap.parse_args()

    tags = load_layout(args.layout)
    target_id = args.target or sorted(tags)[0]
    if target_id not in tags:
        sys.exit(f"tag {target_id} is not in the layout")
    target = tags[target_id]

    K = np.array([[args.fx, 0, args.width / 2], [0, args.fx, args.height_px / 2], [0, 0, 1.0]])
    sprites = {i: marker_image(i) for i in tags}
    s = TAG_SIZE_M / 2
    # TL TR BR BL as a viewer in front of the tag sees them. A tag's y axis points to that viewer's right (x out of the face, z up), not left.
    corner_tag = np.array([[0, -s, s], [0, s, s], [0, s, -s], [0, -s, -s]])

    out_csv = args.out + ".csv"
    writer = cv2.VideoWriter(args.out, cv2.VideoWriter_fourcc(*"mp4v"), args.fps, (args.width, args.height_px))
    if not writer.isOpened():
        sys.exit("could not open the video writer")
    frames = int(args.seconds * args.fps)
    with open(out_csv, "w", newline="") as f:
        csv_out = csv.writer(f)
        csv_out.writerow(["frame", "t", "x", "y", "z", "yaw_deg", "pitch_deg", "tags_in_view"])
        for n in range(frames):
            t = n / args.fps
            cam, yaw, pitch = camera_pose(t, args, target)
            R = robot_to_optical(yaw, pitch)  # optical -> field
            frame = np.full((args.height_px, args.width, 3), 70, np.uint8)
            visible = []
            for tid, (tpos, trot) in tags.items():
                normal = trot @ np.array([1.0, 0.0, 0.0])
                to_cam = cam - tpos
                if np.dot(normal, to_cam) <= 0.05:  # seen from behind
                    continue
                world = (trot @ corner_tag.T).T + tpos
                pc = (R.T @ (world - cam).T).T  # optical coordinates
                if np.any(pc[:, 2] < 0.3):
                    continue
                px = (K @ pc.T).T
                px = (px[:, :2] / px[:, 2:3]).astype(np.float32)
                if px[:, 0].max() < 0 or px[:, 0].min() > args.width or px[:, 1].max() < 0 or px[:, 1].min() > args.height_px:
                    continue
                img, src_corners = sprites[tid]
                # warp the padded sprite so its black-border corners land on the projected corners; the quiet zone follows
                M = cv2.getPerspectiveTransform(src_corners, px)
                warped = cv2.warpPerspective(img, M, (args.width, args.height_px), flags=cv2.INTER_AREA)
                mask = cv2.warpPerspective(np.full(img.shape, 255, np.uint8), M, (args.width, args.height_px), flags=cv2.INTER_NEAREST)
                frame[mask > 0] = cv2.cvtColor(warped, cv2.COLOR_GRAY2BGR)[mask > 0]
                visible.append(tid)
            writer.write(frame)
            csv_out.writerow([n, f"{t:.4f}", f"{cam[0]:.4f}", f"{cam[1]:.4f}", f"{cam[2]:.4f}",
                              f"{math.degrees(yaw):.3f}", f"{math.degrees(pitch):.3f}", " ".join(map(str, visible))])
    writer.release()
    print(f"wrote {args.out} ({frames} frames) and {out_csv}; intrinsics fx=fy={args.fx} cx={args.width/2} cy={args.height_px/2}, tag {TAG_SIZE_M} m")


if __name__ == "__main__":
    main()

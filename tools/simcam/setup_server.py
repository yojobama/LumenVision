#!/usr/bin/env python3
"""Builds the simulated-field graph on a running LumenVision server through its REST API: the rendered video as a source, an AprilTag
detector named "front" with the render's exact pinhole intrinsics and the field layout, and a NetworkTables sink pointed at the machine
that runs the robot side (see lumenlib's LumenSimFieldTest).

    python setup_server.py --video ../../out/sim/field.mp4 --nt-host 172.27.96.1

Uses only the standard library. It changes the device's NetworkTables Settings to point at --nt-host. The intrinsics are not persisted by the
server (a file source has no saved calibration), so give them again after a server restart.
"""
import argparse
import json
import os
import urllib.parse
import urllib.request
import uuid


def call(base, method, path, params=None, body=None, content_type="application/json"):
    url = f"{base}/api/{path}"
    if params:
        url += "?" + urllib.parse.urlencode(params)
    req = urllib.request.Request(url, data=body, method=method, headers={"Content-Type": content_type} if body is not None else {})
    with urllib.request.urlopen(req, timeout=60) as resp:
        text = resp.read().decode()
        return json.loads(text) if text else None


def upload(base, path, field_path):
    boundary = uuid.uuid4().hex
    name = os.path.basename(field_path)
    with open(field_path, "rb") as f:
        data = f.read()
    body = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\nContent-Type: application/octet-stream\r\n\r\n").encode() \
        + data + f"\r\n--{boundary}--\r\n".encode()
    return call(base, "POST", path, body=body, content_type=f"multipart/form-data; boundary={boundary}")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--server", default="http://localhost:5800")
    ap.add_argument("--video", required=True)
    ap.add_argument("--nt-host", required=True, help="address of the robot-side NetworkTables server, as the coprocessor sees it")
    ap.add_argument("--nt-port", type=int, default=5810)
    ap.add_argument("--layout", default="2026-rebuilt-welded", help="a bundled field layout id (GET /api/fieldLayouts)")
    ap.add_argument("--tag-size", type=float, default=0.1651)
    ap.add_argument("--fx", type=float, default=900.0)
    ap.add_argument("--width", type=int, default=1280)
    ap.add_argument("--height", type=int, default=800)
    ap.add_argument("--backend", type=int, default=0, help="0 CPU, 1 Vulkan")
    ap.add_argument("--name", default="front")
    args = ap.parse_args()
    base = args.server.rstrip("/")

    source = upload(base, "videoFileSource/create", args.video)[0]
    sink = call(base, "POST", "apriltagSink/createWithBackend",
                {"name": args.name, "tagSize": args.tag_size, "backend": args.backend, "quadDecimate": 1})
    call(base, "PATCH", "sink/bind", {"SinkID": sink, "SourceID": source})
    intrinsics = {"Fx": args.fx, "Fy": args.fx, "Cx": args.width / 2, "Cy": args.height / 2, "Rms": 0,
                  "DistCoeffs": [0, 0, 0, 0, 0], "ImageWidth": args.width, "ImageHeight": args.height}
    call(base, "PUT", "apriltagSink/calibration", {"sinkId": sink}, json.dumps(intrinsics).encode())
    tags = call(base, "POST", "apriltagSink/fieldLayoutBundled", {"sinkId": sink, "layout": args.layout})
    # the NetworkTables connection lives in the device's Settings (a sink made with createForServer is not restored after a restart or a graph
    # switch), so point Settings at the robot side and make the sink from them
    settings = call(base, "GET", "device/settings")
    settings["NetworkTables"].update({"Mode": "server", "ServerAddress": args.nt_host, "Port": args.nt_port, "RootTable": "lumenvision"})
    call(base, "PUT", "device/settings", body=json.dumps(settings).encode())
    nt = call(base, "POST", "networkTablesSink/createFromSettings", {"name": "nt"})
    call(base, "PATCH", "sink/bind", {"SinkID": nt, "SourceID": sink})
    call(base, "PATCH", "sink/toggle", {"SinkID": sink, "Enabled": "true"})
    call(base, "PATCH", "sink/toggle", {"SinkID": nt, "Enabled": "true"})
    print(json.dumps({"source": source, "detector": sink, "networkTables": nt, "layoutTags": tags}))


if __name__ == "__main__":
    main()

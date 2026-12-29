#!/usr/bin/env python3
"""The virtual camera: writes rendered MJPEG frames (tools/simcam/render_poses.py) into a v4l2loopback device at 30 fps.

    sudo modprobe v4l2loopback video_nr=42 card_label=SimCam exclusive_caps=1

Imported by the measurement scripts; `python3 simcam.py FRAMES_DIR POSE` holds one pose until interrupted.
"""
import fcntl
import glob
import os
import struct
import sys
import threading
import time

DEVICE = '/dev/video42'
FPS = 30
VIDIOC_S_FMT = 0xC0D05605  # _IOWR('V', 5, struct v4l2_format), 208 bytes on 64-bit
VIDIOC_S_PARM = 0xC0CC5616  # _IOWR('V', 22, struct v4l2_streamparm), 204 bytes
V4L2_BUF_TYPE_VIDEO_OUTPUT = 2
MJPG = 0x47504A4D
FIELD_NONE, COLORSPACE_SRGB = 1, 8


class Feeder(threading.Thread):
    """Plays the noise copies of the current pose in a loop. `show(n)` switches pose."""

    def __init__(self, frames_dir, width=1280, height=720, pose=0, device=DEVICE, fps=FPS):
        super().__init__(daemon=True)
        self.dir, self.pose, self.stop = frames_dir, pose, False
        self.cache, self.fps = {}, fps
        self.fd = os.open(device, os.O_RDWR)
        pix = struct.pack('<8I', width, height, MJPG, FIELD_NONE, 0, width * height * 2, COLORSPACE_SRGB, 0)
        fmt = bytearray(208)
        struct.pack_into('<I', fmt, 0, V4L2_BUF_TYPE_VIDEO_OUTPUT)
        fmt[8:8 + len(pix)] = pix
        fcntl.ioctl(self.fd, VIDIOC_S_FMT, fmt)
        parm = bytearray(204)  # type, capability, outputmode, then the time per frame as a fraction
        struct.pack_into('<5I', parm, 0, V4L2_BUF_TYPE_VIDEO_OUTPUT, 0, 0, 1, fps)
        fcntl.ioctl(self.fd, VIDIOC_S_PARM, parm)
        os.write(self.fd, self.frames(pose)[0])

    def frames(self, pose):
        if pose not in self.cache:
            paths = sorted(glob.glob(os.path.join(self.dir, 'p%03d_*.jpg' % pose)))
            if not paths:
                raise FileNotFoundError('no frames for pose %d in %s' % (pose, self.dir))
            self.cache[pose] = [open(p, 'rb').read() for p in paths]
        return self.cache[pose]

    def show(self, pose):
        self.frames(pose)  # read before the feeder needs it
        self.pose = pose

    def run(self):
        next_at, i = time.monotonic(), 0
        while not self.stop:
            frames = self.cache[self.pose]
            os.write(self.fd, frames[i % len(frames)])
            i += 1
            next_at += 1.0 / self.fps
            time.sleep(max(0.0, next_at - time.monotonic()))


if __name__ == '__main__':
    feeder = Feeder(sys.argv[1], pose=int(sys.argv[2]) if len(sys.argv) > 2 else 0)
    feeder.start()
    feeder.join()

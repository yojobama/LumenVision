
## AprilTag, Lenovo camera 1280x720@30, exposure 2 ms, no tag in view
system | runs | frame rate fps | frame age ms (mean / p95) | detect ms | process cores | RSS MB | GPU %
LumenVision Vulkan, shipped defaults, decimation 2 | 2 | 30.0 | 8.6 / 11.5 | 1.0 | 0.17 | 252 | 3
LumenVision Vulkan, shipped defaults, decimation 1 | 2 | 30.0 | 10.5 / 13.3 | 3.2 | 0.21 | 357 | 8
LumenVision Vulkan, ultrafast refine + margin 4, decimation 2 | 2 | 30.0 | 8.8 / 11.8 | 1.0 | 0.16 | 244 | 2
LumenVision Vulkan, ultrafast refine + margin 4, decimation 1 | 2 | 30.0 | 11.1 / 14.8 | 3.1 | 0.19 | 358 | 8
LumenVision CPU (libapriltag, 4 threads), decimation 2 | 2 | 30.0 | 11.2 / 13.8 | 3.7 | 0.40 | 218 | 0
LumenVision CPU (libapriltag, 4 threads), decimation 1 | 2 | 30.0 | 21.7 / 25.4 | 13.5 | 1.20 | 228 | 0
PhotonVision (the same scene):
system | setting | runs | frame rate fps | latency ms (mean / p95) | detect ms | process cores | RSS MB | GPU %
PhotonVision v2026.3.4 (CPU, 4 threads) | decimation 1 | 2 | 29.9 | 27.9 / 33.3 | - | 2.03 | 246 | 0
PhotonVision v2026.3.4 (CPU, 4 threads) | decimation 2 | 2 | 29.9 | 17.2 / 20.1 | - | 1.04 | 234 | 0

## AprilTag, stereo camera, whole 2560x720@60 frame
system | runs | frame rate fps | frame age ms (mean / p95) | detect ms | process cores | RSS MB | GPU %
LumenVision Vulkan, decimation 2 | 1 | 60.1 | 19.5 / 22.9 | 0.7 | 0.13 | 263 | 3
LumenVision Vulkan, decimation 1 | 1 | 60.1 | 19.9 / 23.4 | 1.0 | 0.14 | 489 | 5
LumenVision CPU 4 threads, decimation 2 | 1 | 60.0 | 21.1 / 24.6 | 2.4 | 0.40 | 194 | 0
LumenVision CPU 4 threads, decimation 1 | 1 | 60.1 | 24.7 / 28.2 | 5.6 | 0.99 | 206 | 0
PhotonVision (the same scene):
system | setting | runs | frame rate fps | latency ms (mean / p95) | detect ms | process cores | RSS MB | GPU %
PhotonVision v2026.3.4 (CPU, 4 threads) | decimation 1 | 1 | 29.9 | 39.1 / 44.3 | - | 1.83 | 275 | 0
PhotonVision v2026.3.4 (CPU, 4 threads) | decimation 2 | 1 | 30.0 | 34.2 / 37.1 | - | 1.27 | 260 | 0

## Object detection, YOLOv8n COCO (the same .rknn), Lenovo camera 1280x720@30
system | runs | frame rate fps | frame age ms (mean / p95) | process cores | RSS MB | NPU %
LumenVision | 2 | 30.0 | 24.2 / 26.0 | 0.17 | 200 | 13.2
PhotonVision v2026.3.4 | 2 | 29.8 | 33.2 / 36.0 | 0.74 | 238 | 15.3

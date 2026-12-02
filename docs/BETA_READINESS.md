# Beta readiness check

Run on a development PC (Windows 11 + WSL2 Ubuntu), with no Orange Pi, no real camera and no roboRIO. Anything that needs that hardware is listed under "Not covered".

## Results

| Check | Result |
|---|---|
| LumenCore `ctest` (WSL, OpenCV 5.1, vkapriltag 2.0.0-pre2) | Pass when run serially. Run in parallel, the thermal and NetworkTables tests are flaky. |
| Vulkan AprilTag tests | Pass on lavapipe (software Vulkan, `APRILTAG_VK_ALLOW_CPU=1`). Not run on a real GPU. |
| `Server.Tests` (.NET) | 327 pass |
| `lumenlib` Gradle tests | Pass |
| Robot project build | Pass |
| Windows native build (MSVC 19.52, OpenCV 5.1 built from source, ONNX on, Release) | LumenCore `ctest` 245/245 (the two Rockchip hardware tests skip); `Server.Tests` 328/328. The record-sink test needed a 1 ms timer request on Windows (the default 15.6 ms tick dropped frames). |
| Live webcam on the Windows server (built-in Lenovo camera, 640x480) | Frames arrive and are real (checked by pixel statistics, not looked at); an AprilTag detector runs on the source; setting a 90° transform on the live camera turns the stream to 480x640. No calibration board was available, so rotated calibration was not run on this camera. |
| Rotated, mirrored or cropped camera calibration | C++ round-trip tests and .NET tests pass |
| Simulated field (rendered AprilTag video, Server on WSL, `LumenSimFieldTest` as the robot side over NT4) | 887 results, 887 with a multi-tag pose, no sequence gaps. Position error to the rendered path: median 1.5 mm, p95 6.8 mm, max 15.7 mm. Yaw error: median 0.03°, max 0.33°. |

## Bug found and fixed during the run

Activating a graph profile left the NetworkTables sink connected (heartbeat advancing) but publishing no per-node results. The control service remembers which node names it has already given each NetworkTables sink, and `SinkManager.DeleteSink` never cleared that memory. A profile restores sinks under their old ids, so the new sinks were never given their node names. `DeleteSink` now calls `NetworkTablesControlService.ForgetSink`. After the fix, activating the profile publishes results again. A `Server.Tests` regression test fails without the fix and passes with it.

## Known issues (not blockers on their own)

- **Camera intrinsics are not persisted for file sources.** After a restart or a graph switch they must be set again (`PUT apriltagSink/calibration`). Real cameras store calibrations by device path and resolution and are not affected.
- **NetworkTables sinks made with `createForServer` are not restored** after a restart or graph switch. Use `createFromSettings` with the device Settings instead (`tools/simcam/setup_server.py` does).
- **Windows to WSL localhost relay stalls** under load. Use the WSL address when running the Server in WSL. This is a dev-environment quirk.

## Not covered

- Orange Pi hardware: RGA, MPP hardware JPEG decode, RKNN, real cameras, systemd service, install script on a fresh image.
- Vulkan AprilTag on a real GPU (only lavapipe was available).
- The Windows build is Release only (the OpenCV 5.1 build has no Debug libraries), and the Windows run used `ONNX` on CPU only.
- A USB camera other than the built-in one (the `32E4:0035` 3D USB camera was not connected), and any camera from WSL.
- `simulateJava` GUI run of the robot project.

## Verdict

No software blocker remains from this run. The path from rendered camera frames to published field pose works end to end and is accurate to millimetres. The first public beta should still wait for one run on real Orange Pi hardware, which this check could not provide.

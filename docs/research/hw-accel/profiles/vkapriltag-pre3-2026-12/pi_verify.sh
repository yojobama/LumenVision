#!/bin/bash
# option persistence on the live service, then the hardware tests under AddressSanitizer
cd ~/bench
sudo cp data.json.orig /opt/lumenvision/data.json; sudo systemctl start lumenvision; sleep 8
timeout 200 python3 persist_check.py frames-cov
sudo systemctl stop lumenvision
# the test binary has the CI runner's paths to its test pictures compiled in
T=/home/runner/work/LumenVision/LumenVision
sudo mkdir -p $T/tests/data $T/third_party/vkapriltag/apriltags_vulkan
sudo cp pre3/apriltags_vulkan/grayimage.pgm $T/third_party/vkapriltag/apriltags_vulkan/
chmod +x asan/lumencore-asan-arm64/LumenCoreTests
VK_ICD_FILENAMES=/usr/share/vulkan/icd.d/libmali.json LD_LIBRARY_PATH=$PWD/asan/lumencore-asan-arm64:/opt/lumenvision ASAN_OPTIONS=detect_leaks=0 \
  timeout 900 asan/lumencore-asan-arm64/LumenCoreTests '[apriltag]' > asan.log 2>&1
echo "asan exit $?"
grep -E "test cases|assertions|ERROR: AddressSanitizer|runtime error|SKIPPED|FAILED" asan.log | sort | uniq -c | head -30
sudo rm -rf /home/runner

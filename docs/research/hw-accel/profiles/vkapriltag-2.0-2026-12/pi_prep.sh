#!/bin/bash
# builds the library tools for 2.0.0, then the hardware tests under AddressSanitizer, each in its own short hold of /tmp/pi.lock
cd ~/bench/v2
flock -w 3600 /tmp/pi.lock bash -c 'cmake -S vkapriltag -B build -DCMAKE_BUILD_TYPE=Release > cmake.log 2>&1 && cmake --build build --target vk_eval -j8 > build.log 2>&1; echo "build exit $?"'
sleep 30
# the test binary has the CI runner's paths to its test pictures compiled in
flock -w 3600 /tmp/pi.lock bash -c '
  sudo systemctl stop lumenvision
  T=/home/runner/work/LumenVision/LumenVision
  sudo mkdir -p $T/tests/data/apriltag && sudo cp grayimage.pgm $T/tests/data/apriltag/
  chmod +x asan/LumenCoreTests
  VK_ICD_FILENAMES=/usr/share/vulkan/icd.d/libmali.json LD_LIBRARY_PATH=$PWD/asan:/opt/lumenvision ASAN_OPTIONS=detect_leaks=0 \
    timeout 900 asan/LumenCoreTests "[apriltag]" > asan.log 2>&1
  echo "asan exit $?"
  grep -E "test cases|All tests|ERROR: AddressSanitizer|runtime error|SKIPPED|FAILED" asan.log | sort | uniq -c | head -30
  sudo rm -rf /home/runner
  sudo systemctl start lumenvision
'
echo PREP DONE

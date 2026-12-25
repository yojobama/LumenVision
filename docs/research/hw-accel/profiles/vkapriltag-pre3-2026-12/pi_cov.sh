#!/bin/bash
# the partly covered poses (frames-cov) on both programs, locked like pi_run.sh
cd ~/bench
flock -w 3600 /tmp/pi.lock bash -c '
  sudo cp data.json.orig /opt/lumenvision/data.json
  for c in "cpu-dec1:backend=APRILTAG_BACKEND_CPU,nthreads=4" "cpu-dec2:backend=APRILTAG_BACKEND_CPU,nthreads=4,quadDecimate=2" "vk-dec1:" "vk-dec2:quadDecimate=2" \
           "vk-polish:polish=true" "vk-hull:hullQuad=true" "vk-hull-dec2:hullQuad=true,quadDecimate=2" "vk-rescue-dec2:smallTagRescue=true,quadDecimate=2"; do
    sudo systemctl start lumenvision; sleep 6
    timeout 90 python3 lv_bench.py pose frames-cov lv-pose.jsonl "$c" || echo "FAILED $c"
  done
  sudo systemctl stop lumenvision
'
sleep 30
flock -w 3600 /tmp/pi.lock bash -c '
  cd pv; sudo nice -n -10 sudo -u lumen -- taskset -c 4-7 nohup ../jre/bin/java -jar photonvision-v2026.3.4-linuxarm64.jar -n > ../pv.log 2>&1 &
  sleep 40
  timeout 200 python3 pv_bench.py pose frames-cov pv-pose.jsonl pv-dec1:decimate=1 pv-dec2:decimate=2 || echo FAILED pv
  sudo kill $(pgrep -f "^../jre/bin/java -jar photonvision-v2026")
  sleep 5
'
echo COV DONE

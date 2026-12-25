#!/bin/bash
# Runs the timing and LumenVision measurements in short chunks, each under /tmp/pi.lock so other users of the board
# are never measured at the same time. The service is stopped after every chunk.
cd ~/bench
chunk() { # name, command
  echo "== $(date +%T) $1"
  flock -w 3600 /tmp/pi.lock bash -c "
    sudo systemctl stop lumenvision
    for p in /sys/devices/system/cpu/cpufreq/policy[46]; do echo performance | sudo tee \$p/scaling_governor >/dev/null; done
    $2
    sudo systemctl stop lumenvision; sudo rm -f /etc/systemd/system/lumenvision.service.d/90-bench.conf; sudo systemctl daemon-reload
  " || echo "FAILED $1"
  sleep 30
}
lv() { # pose|cost, config, [environment for the service]
  local env=""
  [ -n "$3" ] && env="printf '[Service]\nEnvironment=$3\n' | sudo tee /etc/systemd/system/lumenvision.service.d/90-bench.conf >/dev/null; sudo systemctl daemon-reload"
  chunk "lv $1 $2 $3" "$env
    sudo cp data.json.orig /opt/lumenvision/data.json; sudo systemctl start lumenvision; sleep 8
    timeout 420 python3 lv_bench.py $1 frames lv-$1.jsonl '$2' || echo FAILED $2"
}
for r in 1 2 3; do chunk "library round $r" "bash lib_bench.sh $r"; done
# cpu-dec1 poses were recorded before; drop anything from the interrupted second configuration
grep '"config": "cpu-dec1"' lv-pose.jsonl > lv-pose.tmp; mv lv-pose.tmp lv-pose.jsonl; rm -f lv-cost.jsonl
V=APRILTAG_BACKEND_CPU,nthreads=4
lv pose "cpu-dec2:backend=$V,quadDecimate=2"
lv pose "vk-dec1:"
lv pose "vk-dec2:quadDecimate=2"
lv pose "vk-polish:polish=true"
lv pose "vk-hull:hullQuad=true"
lv pose "vk-rescue-dec2:smallTagRescue=true,quadDecimate=2"
for c in "cpu-dec1:backend=$V" "cpu-dec2:backend=$V,quadDecimate=2" "vk-dec1:" "vk-dec2:quadDecimate=2" "vk-polish:polish=true" \
         "vk-hull:hullQuad=true" "vk-rescue-dec2:smallTagRescue=true,quadDecimate=2" "vk-pipelined:mode=APRILTAG_MODE_PIPELINED" \
         "vk-tracking:mode=APRILTAG_MODE_TRACKING" "vk-levels:levels=1:0:40;4b:40:0"; do lv cost "$c"; done
lv cost "vk-nopoll:" APRILTAG_VK_FLAG_POLL=0
lv cost "vk-g29:" VK_ICD_FILENAMES=/opt/mali-g29p1/icd.json
echo ALL DONE

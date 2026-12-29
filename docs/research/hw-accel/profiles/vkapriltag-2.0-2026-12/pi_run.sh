#!/bin/bash
# Library timing, then LumenVision on the virtual camera with the 2.0.0 development package: short chunks, each under
# /tmp/pi.lock. The release package and the graph that was there are restored by pi_restore.sh.
cd ~/bench
chunk() { # name, command
  echo "== $(date +%T) $1"
  flock -w 3600 /tmp/pi.lock bash -c "
    sudo systemctl stop lumenvision
    G=\$(cat /sys/devices/system/cpu/cpufreq/policy4/scaling_governor)
    for p in /sys/devices/system/cpu/cpufreq/policy[46]; do echo performance | sudo tee \$p/scaling_governor >/dev/null; done
    $2
    sudo systemctl stop lumenvision; sudo rm -f /etc/systemd/system/lumenvision.service.d/90-bench.conf; sudo systemctl daemon-reload
    for p in /sys/devices/system/cpu/cpufreq/policy[46]; do echo \$G | sudo tee \$p/scaling_governor >/dev/null; done
  " || echo "FAILED $1"
  sleep 20
}
for p in /sys/devices/system/cpu/cpufreq/policy*; do echo "$p $(cat $p/scaling_governor)"; done
rm -f v2/lib.tsv v2/lv-*.jsonl
for r in 1 2 3; do chunk "library round $r" "bash v2/lib_bench.sh $r"; done
chunk "corpus" "bash v2/corpus.sh"
chunk "install 2.0" "sudo dpkg -i v2/lumenvision-2.0.deb > v2/deb.log 2>&1; sudo modprobe v4l2loopback video_nr=42 card_label=SimCam exclusive_caps=1"
lv() { # pose|cost, frames folder, output, config, [environment for the service]
  local env=""
  [ -n "$5" ] && env="printf '[Service]\nEnvironment=$5\n' | sudo tee /etc/systemd/system/lumenvision.service.d/90-bench.conf >/dev/null; sudo systemctl daemon-reload"
  chunk "lv $1 $3 $4" "sudo mkdir -p /etc/systemd/system/lumenvision.service.d; $env
    sudo cp data.json.orig /opt/lumenvision/data.json; sudo systemctl start lumenvision; sleep 8
    timeout 420 python3 lv_bench.py $1 $2 v2/$3 '$4' || echo FAILED $3"
}
V=APRILTAG_BACKEND_CPU,nthreads=4
CONFIGS=("cpu-dec1:backend=$V" "cpu-dec2:backend=$V,quadDecimate=2" "vk-dec1:" "vk-dec2:quadDecimate=2" "vk-polish:polish=true" "vk-hull:hullQuad=true" "vk-rescue-dec2:smallTagRescue=true,quadDecimate=2")
for c in "${CONFIGS[@]}"; do lv pose frames lv-pose.jsonl "$c"; done
for c in "${CONFIGS[@]}" "vk-hull-dec2:hullQuad=true,quadDecimate=2"; do lv pose frames-cov lv-pose.jsonl "$c"; done
for c in "${CONFIGS[@]}" "vk-pipelined:mode=APRILTAG_MODE_PIPELINED" "vk-tracking:mode=APRILTAG_MODE_TRACKING" \
         "vk-gpurefine:gpuRefine=true" "vk-gpupolish:polish=true,gpuPolish=true" "vk-cputhreshold:cpuThreshold=true"; do lv cost frames lv-cost.jsonl "$c"; done
lv cost frames lv-cost.jsonl "vk-g29:" VK_ICD_FILENAMES=/opt/mali-g29p1/icd.json
for c in "cpu-wide-dec2:backend=$V,quadDecimate=2" "cpu-wide-dec1:backend=$V" "vk-wide-dec2:quadDecimate=2" "vk-wide-dec1:"; do lv cost frames-wide lv-wide.jsonl "$c"; done
echo ALL DONE

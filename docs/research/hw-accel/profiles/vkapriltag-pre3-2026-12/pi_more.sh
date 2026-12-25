#!/bin/bash
# the covered-tag poses, the multi-level cost, the 2560x720 frame and object detection, locked like pi_run.sh
cd ~/bench
chunk() {
  echo "== $(date +%T) $1"
  flock -w 3600 /tmp/pi.lock bash -c "
    sudo systemctl stop lumenvision
    sudo cp data.json.orig /opt/lumenvision/data.json
    $2
    sudo systemctl stop lumenvision
  " || echo "FAILED $1"
  sleep 30
}
V=APRILTAG_BACKEND_CPU,nthreads=4
CONFIGS="'cpu-dec1:backend=$V' 'cpu-dec2:backend=$V,quadDecimate=2' 'vk-dec1:' 'vk-dec2:quadDecimate=2' 'vk-polish:polish=true' \
  'vk-hull:hullQuad=true' 'vk-hull-dec2:hullQuad=true,quadDecimate=2' 'vk-rescue-dec2:smallTagRescue=true,quadDecimate=2'"
chunk "lv covered" "for c in $CONFIGS; do sudo cp data.json.orig /opt/lumenvision/data.json; sudo systemctl start lumenvision; sleep 6
  timeout 90 python3 lv_bench.py pose frames-cov lv-pose.jsonl \"\$c\" || echo FAILED cov; sudo systemctl stop lumenvision; done"
chunk "pv covered" "cd pv; sudo nice -n -10 sudo -u lumen -- taskset -c 4-7 nohup ../jre/bin/java -jar photonvision-v2026.3.4-linuxarm64.jar -n > ../pv.log 2>&1 &
  sleep 40; cd ~/bench
  timeout 200 python3 pv_bench.py pose frames-cov pv-pose.jsonl pv-dec1:decimate=1 pv-dec2:decimate=2 || echo FAILED pv
  sudo kill \$(pgrep -f '^../jre/bin/java -jar photonvision-v2026'); sleep 5"
chunk "lv levels" "sudo systemctl start lumenvision; sleep 8; timeout 300 python3 lv_bench.py cost frames lv-cost.jsonl 'vk-levels:levels=1:0-40;4b:40-0' || echo FAILED levels"
for c in "'cpu-wide-dec2:backend=$V,quadDecimate=2' 'cpu-wide-dec1:backend=$V'" "'vk-wide-dec2:quadDecimate=2' 'vk-wide-dec1:'"; do
  chunk "lv wide" "sudo systemctl start lumenvision; sleep 8; timeout 300 python3 lv_bench.py cost frames-wide lv-wide.jsonl $c || echo FAILED wide"
done
chunk "lv od" "sudo systemctl start lumenvision; sleep 8; timeout 200 python3 lv_od.py frames-od pv/photonvision_config/models/yolov8nCOCO.rknn lv-od.jsonl || echo FAILED od"
chunk "pv wide" "timeout 400 python3 pv_more.py wide frames-wide pv-wide.jsonl || echo FAILED pvwide"
chunk "pv od" "timeout 300 python3 pv_more.py od frames-od pv-od.jsonl || echo FAILED pvod"
echo MORE DONE

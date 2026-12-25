#!/bin/bash
# cpu-dec1 poses again (the first recording had no calibration), in the same locked way as pi_run.sh
cd ~/bench
flock -w 3600 /tmp/pi.lock bash -c "
  sed -i '/\"config\": \"cpu-dec1\"/d' lv-pose.jsonl
  sudo cp data.json.orig /opt/lumenvision/data.json; sudo systemctl start lumenvision; sleep 8
  timeout 420 python3 lv_bench.py pose frames lv-pose.jsonl 'cpu-dec1:backend=APRILTAG_BACKEND_CPU,nthreads=4' || echo FAILED cpu-dec1
  sudo systemctl stop lumenvision
"
echo REDO DONE

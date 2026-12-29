#!/bin/bash
# the release package, the graph and the service as they were before pi_run.sh
cd ~/bench
flock -w 3600 /tmp/pi.lock bash -c '
  sudo systemctl stop lumenvision
  sudo dpkg -i release.deb > v2/deb-restore.log 2>&1
  sudo systemctl stop lumenvision
  sudo cp data.json.before-2.0 /opt/lumenvision/data.json
  sudo rm -f /opt/lumenvision/calibrations.json
  sudo rm -f /etc/systemd/system/lumenvision.service.d/90-bench.conf; sudo systemctl daemon-reload
  sudo modprobe -r v4l2loopback
  sudo systemctl start lumenvision; sleep 5
'
dpkg-query -W lumenvision-backend; systemctl is-active lumenvision; lsmod | grep -c v4l2loopback; sudo cmp data.json.before-2.0 /opt/lumenvision/data.json && echo graph-restored

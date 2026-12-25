#!/bin/bash
# recall, false detections and corner error of the library on its committed corpus
cd ~/bench; export PATH=$PWD/shim:$PATH; rm -f corpus.txt
E=pre3/apriltags_vulkan/tools/eval.sh; C=pre3/apriltags_vulkan/tests/corpus
for dec in 1 2; do
  for v in pre2:base: pre3:base: pre3:hull:APRILTAG_VK_HULL_QUAD=1 pre3:polish:APRILTAG_VK_POLISH=1 pre3:rescue:APRILTAG_VK_SMALL_RESCUE=1 pre3:levels:; do
    IFS=: read ver opt env <<<"$v"
    extra=(); [ $opt = levels ] && { [ $dec = 2 ] || continue; extra=(--levels 1:0:40,4b:40:0); }
    echo "== $ver $opt decimation $dec" >> corpus.txt
    env $env bash $E -e build-$ver/tools/vk_eval -c $C -o out-corpus/$ver-$opt-$dec -b /nonexistent -- --decimation $dec "${extra[@]}" >> corpus.txt 2>&1
  done
done

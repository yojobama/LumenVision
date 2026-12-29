#!/bin/bash
# library timing, 2.0.0-pre3 (build-pre3) against 2.0.0 (v2/build), one line per run in v2/lib.tsv; pass the round number.
cd ~/bench
G24=/usr/share/vulkan/icd.d/libmali.json; G29=/opt/mali-g29p1/icd.json
for s in 480 1080; do ls $PWD/sizes/$s/p*_0.jpg > list-$s.txt; done; ls $PWD/poses/p*_0.jpg > list-720.txt
# the sixteen-tag scene
CROWD=$(python3 -c 'import json;print("%03d"%next(p["index"] for p in json.load(open("frames/poses.json"))["poses"] if p["group"]=="crowd"))')
ls $PWD/frames/p${CROWD}_*.jpg > list-crowd.txt
run() { # round version driver size decimation option [vk_eval flags...]
  local round=$1 ver=$2 drv=$3 size=$4 dec=$5 opt=$6; shift 6
  local icd=$G24 build=build-pre3; [ $drv = g29 ] && icd=$G29; [ $ver = 2.0 ] && build=v2/build
  local out; out=$( { TIMEFORMAT='cpu %U %S wall %R'; time env VK_ICD_FILENAMES=$icd ./$build/tools/vk_eval --list list-$size.txt --decimation $dec --iterations 20 --warmup 3 --out v2/dets-$ver-$drv-$size-$dec-$opt.txt "$@"; } 2>&1 )
  printf '%s\t%s\t%s\t%s\t%s\t%s\t%s\t%s\n' $round $ver $drv $size $dec $opt "$(echo "$out" | sed -n 's/.*median_total=\([0-9.]*\) ms.*/\1/p' | tail -1)" "$(echo "$out" | grep '^cpu ')" >> v2/lib.tsv
}
round=$1
for size in 480 720 1080; do for dec in 1 2; do
  run $round pre3 g24 $size $dec base
  run $round 2.0 g24 $size $dec base
done; done
for dec in 1 2; do
  run $round 2.0 g29 720 $dec base
  run $round 2.0 g24 720 $dec hull --hull-quad
  run $round 2.0 g24 720 $dec polish --polish
  run $round 2.0 g24 720 $dec rescue --small-rescue
  run $round 2.0 g24 720 $dec cputhreshold --cpu-threshold
  run $round 2.0 g24 crowd $dec base
  run $round 2.0 g24 crowd $dec gpurefine --gpu-refine
  run $round 2.0 g24 crowd $dec polish --polish
  run $round 2.0 g24 crowd $dec gpupolish --polish --gpu-polish
  run $round 2.0 g24 crowd $dec cputhreshold --cpu-threshold
done
run $round 2.0 g24 720 2 levels --levels 1:0:40,4b:40:0

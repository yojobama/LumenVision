#!/bin/bash
# library timing: versions, drivers, sizes, decimations and options. One line per run in lib.tsv; pass the round (1, 2 or 3) to run one round.
cd ~/bench
G24=/usr/share/vulkan/icd.d/libmali.json; G29=/opt/mali-g29p1/icd.json
for s in 480 1080; do ls $PWD/sizes/$s/p*_0.jpg > list-$s.txt; done; ls $PWD/poses/p*_0.jpg > list-720.txt
run() { # round version driver size decimation option-name [env...]
  local round=$1 ver=$2 drv=$3 size=$4 dec=$5 opt=$6; shift 6
  local icd=$G24; [ $drv = g29 ] && icd=$G29
  local extra=(); [ $opt = levels ] && extra=(--levels 1:0:40,4b:40:0)
  local out; out=$( { TIMEFORMAT='cpu %U %S wall %R'; time env VK_ICD_FILENAMES=$icd "$@" ./build-$ver/tools/vk_eval --list list-$size.txt --decimation $dec --iterations 20 --warmup 3 --out dets-$ver-$drv-$size-$dec-$opt.txt "${extra[@]}"; } 2>&1 )
  printf '%s\t%s\t%s\t%s\t%s\t%s\t%s\t%s\n' $round $ver $drv $size $dec $opt "$(echo "$out" | sed -n 's/.*median_total=\([0-9.]*\) ms.*/\1/p' | tail -1)" "$(echo "$out" | grep '^cpu ')" >> lib.tsv
}
[ "${1:-1}" = 1 ] && rm -f lib.tsv
for round in ${1:-1 2 3}; do
  for size in 480 720 1080; do for dec in 1 2; do
    for drv in g24 g29; do
      run $round pre2 $drv $size $dec base
      run $round pre3 $drv $size $dec base
    done
  done; done
  for dec in 1 2; do for drv in g24 g29; do
    run $round pre3 $drv 720 $dec hull APRILTAG_VK_HULL_QUAD=1
    run $round pre3 $drv 720 $dec polish APRILTAG_VK_POLISH=1
    run $round pre3 $drv 720 $dec rescue APRILTAG_VK_SMALL_RESCUE=1
    run $round pre3 $drv 720 $dec cputhreshold APRILTAG_VK_CPU_THRESHOLD=1
  done; done
  run $round pre3 g24 720 2 levels
  run $round pre3 g29 720 2 levels
done
echo DONE $(wc -l < lib.tsv)

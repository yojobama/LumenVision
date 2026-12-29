#!/bin/bash
# recall, false detections and corner error of 2.0.0 on its committed corpus
cd ~/bench/v2; export PATH=$HOME/bench/shim:$PATH; rm -f corpus.txt
E=vkapriltag/tools/eval.sh; C=vkapriltag/tests/corpus
for dec in 1 2; do
  for opt in base hull polish rescue gpurefine gpupolish levels; do
    case $opt in base) flags=();; hull) flags=(--hull-quad);; polish) flags=(--polish);; rescue) flags=(--small-rescue);;
      gpurefine) flags=(--gpu-refine);; gpupolish) flags=(--polish --gpu-polish);;
      levels) [ $dec = 2 ] || continue; flags=(--levels 1:0:40,4b:40:0);; esac
    echo "== 2.0 $opt decimation $dec" >> corpus.txt
    bash $E -e build/tools/vk_eval -c $C -o out-corpus/$opt-$dec -b /nonexistent -- --decimation $dec "${flags[@]}" >> corpus.txt 2>&1
  done
done

#!/usr/bin/env python3
"""The accuracy figures of site/benchmarks.html from a pose sweep: python summarize.py lv-pose.jsonl"""
import sys
import numpy as np
from analyze import analyse

GROUPS = {'one or two tags': ('single', 'multi'), 'camera from two tags': ('multitag-solve',), 'far': ('far',),
          'blur and noise': ('blur-noise',), 'covered corner': ('covered-border',)}

for path in sys.argv[1:]:
    for config, rows in analyse(path).items():
        for title, groups in GROUPS.items():
            chosen = [r for r in rows if r['group'] in groups]
            found = [r for r in chosen if 't' in r]
            if not chosen:
                continue
            line = '%-15s %-21s n=%2d found %5.1f%%' % (config, title, len(chosen), 100 * np.mean([r['rate'] for r in chosen]))
            if found:
                t, r = [100 * x['t'] for x in found], [x['r'] for x in found]
                line += '  cm %.2f / %.2f  deg %.2f / %.2f  flipped %.1f%%' % (
                    np.median(t), np.percentile(t, 95), np.median(r), np.percentile(r, 95), 100 * np.mean([x['flip'] for x in found]))
            print(line)

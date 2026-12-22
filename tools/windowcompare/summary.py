#!/usr/bin/env python3
"""summary.py FILE.json ... : one table (median / worst) over the sessions of tools/windowcompare/run.sh, per window.
Give it the sessions of one data set; compare modes only within one table."""
import json
import statistics as st
import sys

OPEN = [('open_to_drawn_ms', 'open to drawn, wall'), ('main_cpu_above_idle_ms', 'main thread CPU, above an idle frame'),
        ('main_cpu_5_frames_above_idle_ms', 'main thread CPU, first 5 frames, above idle'), ('open_call_cpu_ms', 'of it inside the open call'),
        ('pool_cpu_ms', 'worker CPU'), ('alloc_mb', 'main thread allocation, MB'),
        ('cycle_main_cpu_above_idle_ms', 'open + close: main thread CPU above idle'),
        ('cycle_all_cpu_above_idle_ms', 'open + close: CPU of all threads above idle'),
        ('cycle_worst_frame_cpu_ms', 'open + close: worst frame, main CPU'), ('cycle_alloc_mb', 'open + close: main thread allocation, MB')]
KINDS = [('first', 'first open of the session'), ('first of mode', "mode's first open in a running session"), ('repeat', 'repeat open')]
STEPS = [('scroll_down', 'scroll down'), ('scroll_up', 'scroll up'), ('scroll_no_tooltip_down', 'scroll down, no tooltip'),
         ('scroll_no_tooltip_up', 'scroll up, no tooltip'), ('hover', 'mouse over the window'), ('move', 'move an item'),
         ('receive_20', 'receive 20 items')]


def cell(v, f='{:.1f}'):
    v = list(v)
    return f.format(st.median(v)) + ' / ' + f.format(max(v)) if v else '-'


def row(name, cells):
    print('| ' + ' | '.join([name] + cells) + ' |')


def table(window, ds):
    modes = list(dict.fromkeys(o['mode'] for d in ds for o in d['opens']))
    loads = [o['load'] for d in ds for o in d['opens']]
    print(f"\n### {window}: {len(ds)} sessions, window {ds[0]['size']}, load average {min(loads):.0f}-{max(loads):.0f} "
          f"(median {st.median(loads):.0f}), failures {sum(d['failures'] for d in ds)}\n")
    row('ms unless named (median / worst)', modes)
    row('---', ['---'] * len(modes))
    for kind, label in KINDS:
        of = {m: [o for d in ds for o in d['opens'] if o['mode'] == m and o['kind'] == kind] for m in modes}
        if not any(of.values()):
            continue
        row(f'**{label}**, opens', [str(len(of[m])) for m in modes])
        for k, n in OPEN:
            row(n, [cell(o[k] for o in of[m] if k in o) for m in modes])
    hs = {m: [h for d in ds for h in d['heavy'] if h['mode'] == m] for m in modes}
    if not any(hs.values()):
        return
    row('**steps**, samples', [str(len(hs[m])) for m in modes])
    for k, n in STEPS:
        if not any(k in h for m in modes for h in hs[m]):
            continue
        for a, what in (('cpu_worst', 'worst frame, main CPU'), ('wall_worst', 'worst frame, wall'), ('cpu_median', 'median frame, main CPU')):
            row(f'{n}: {what}', [cell(h[k][a] for h in hs[m] if k in h) for m in modes])
    for k, n in (('idle_closed', 'idle frame, closed'), ('idle_open', 'idle frame, open')):
        row(n + ': main CPU', [cell((h[k]['cpu_median'] for h in hs[m] if k in h), '{:.2f}') for m in modes])
        row(n + ': bytes', [cell((h[k]['bytes_median'] for h in hs[m] if k in h), '{:.0f}') for m in modes])
    for k in ('heap_mb', 'engine_mb', 'video_mb', 'nodes', 'orphans', 'objects'):
        def mid(m, when):
            v = [h['memory_' + when][k] for h in hs[m] if 'memory_' + when in h]
            return f'{st.median(v):.0f}' if v else '-'
        row(f'{k}: closed, open (medians)', [f"{mid(m, 'closed')}, {mid(m, 'open')}" for m in modes])


windows = {}
for f in sys.argv[1:]:
    with open(f) as h:
        d = json.load(h)
    if d.get('opens'):
        windows.setdefault(d['window'], []).append(d)
for name, sessions in windows.items():
    table(name, sessions)

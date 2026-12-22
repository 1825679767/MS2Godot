# Stall recorder

Finds out where a long frame's time went. Two parts:

- `game/scripts/StallRecorder.cs`, in the game. It is off unless `MS2_STALL` is set; when it is off, nothing is created and
  nothing runs per frame.
  - `MS2_STALL=<path>.tsv` turns it on and names the file it writes.
  - `MS2_STALL_MS` (default 50) is the frame length that counts as a stall.
  - `MS2_STALL_SAMPLE_MS` (default 2) is the sampler's interval.

  For each stall it writes one row with:
  - the time per engine phase;
  - the main thread's CPU, runqueue and blocked time, from the kernel;
  - page faults, GC, allocation, JIT and pipeline compilations;
  - what a sampler thread saw while the frame ran long: thread state, wait channel, system call, and the file name for a
    file read;
  - machine pressure (PSI) and the other CPUs' load.

  It also writes count rows (frames over 50, 100 and 250 ms) every minute, and per step when `StallRecorder.Step` changes. The live
  harness sets `Step` to its current step, and the perf gate (tools/perfgate) to the window it is timing
  (`start <window>` for the frame its start ran in: the census and forced collections, outside frame_ms).
  A headless run (the perf gate's) draws nothing, so the frame ends where the next frame's first hook runs: its `post` holds
  everything after `_Process` up to then, and `draw` is 0. Before, no headless frame ever ended and no row was written.
- `stall-perf.py` puts a `perf record` of the same run under each stall row. For each stall it shows the main thread's on-CPU
  samples (hottest leaves, hottest inclusive functions) and its off-CPU spans (preempted, or gave the CPU up). JIT-compiled .NET
  frames are named from the runtime's perf map.

## Recording

```sh
MS2_STALL=$OUT/stalls.tsv DOTNET_PerfMapEnabled=1 DOTNET_PerfMapJitDumpPath=$OUT/map TMPDIR=$OUT/map ./MS2Godot.x86_64 ... &
perf record -k CLOCK_MONOTONIC --switch-events -F 499 --user-callchains -g -p <game pid> -o $OUT/perf.data
tools/stall/stall-perf.py $OUT/stalls.tsv $OUT/perf.data --maps $OUT/map --min-ms 100 > $OUT/join.txt
```

Here `<game pid>` is the game process (with the editor launcher, its child). The game's main thread id is its process id.
`perf` only looks for perf maps in /tmp, so the script resolves JIT frames itself from `--maps`. A Release export with
symbols names Godot's own frames.

## Reading a row

| Column | Meaning |
| --- | --- |
| `input`, `phys`, `gap`, `proc`, `post`, `draw` | Milliseconds per phase. `input` covers what runs before the first physics step: window events, input, frame pacing. `gap` is between physics and `_Process`. `post` covers deferred calls and the message queue after `_Process`. They add up to `frame_ms`. With the render thread `draw` runs on to the next iteration's first step, and a frame can hold parts of two iterations. |
| `cpu_ms`, `runq_ms`, `blocked_ms` | From the kernel's per-thread schedstat. High `runq_ms` means another thread or process had the CPU. High `blocked_ms` means a lock, I/O, a page fault, or a wait on the GPU driver or the X server. |
| `wchan`, `syscall` | Counts over the sampler's samples, for example `folio_wait_bit_common=13` with `pread64:Model.m2d=13`. That pair means a page-cache miss in a file read on the main thread. |
| `psi_*_ms`, `other_cpus_busy` | How busy the rest of the machine was during the stall. They tell a stall caused by the test machine apart from our own cost. |
| `covered` | 1 when the frame drew a loading screen (a field move's or the first field's). Its time is load time behind a still picture, not a stutter in play. |
| `kind` = `minute` or `step` | Count rows. `frame_ms` holds the worst frame, `input` the frame count, `phys`/`gap`/`proc` the counts over 50/100/250 ms, `post` the seconds the row spans. `covered` is `a/b/c`: of the frames over 50/100/250 ms, those under a loading screen. |

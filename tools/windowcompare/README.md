# Comparing a window's modes

When a window gets a second way to be built (an own window in place of its movie, say), this measures both side by side in one session: the open, the scroll, the mouse over the window, memory and idle cost. The arguments and what each row means are in `game/tests/WindowCompareCheck.cs`.

```sh
export MS2_DATA="<client>/Data"
(cd game && dotnet build)
tools/windowcompare/run.sh OUT --window inventory --setting OriginalInventory --modes native=false,classic=true          # 10 repeat opens a mode, 3 rounds of the steps
tools/windowcompare/run.sh OUT --window inventory --setting OriginalInventory --modes native=false --rounds 0 --heavy 0   # a launch for the first open alone
python3 -I tools/windowcompare/summary.py OUT/*.json
```

- `--setting` names a static property of `Settings` that the window reads at each open. The scene prints a note when both modes open the same nodes, which mostly means that the window does not read it.
- Judge by the main thread's CPU time. On a virtual display the wall time to the drawn frame is mostly the display.
- A first open needs launches of its own, some with each mode first, as the first window of a session also pays for what all windows share.
- Work a mode moves to a worker or to a later frame shows in "worker CPU" and in the "open + close" rows. Compare those as well before calling a cost removed.
- Run both data sets: the KMS and the GMS2 movie of one window can be built differently.

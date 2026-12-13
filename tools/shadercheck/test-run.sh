#!/bin/bash
# tools/shadercheck/test-run.sh: tests run.sh's exit code with a fake engine (no GPU, no display): a script that prints what the
# scene prints and then dies of SIGABRT (or exits). Prints one line per case and "shadercheck run.sh: ok" when all hold.
set -u
here=$(cd "$(dirname "$0")" && pwd)
base=${TMPDIR:-$(dirname "$(cd "$here/../.." && pwd)")/tmp}
mkdir -p "$base"
work=$(mktemp -d "$base/shadercheck-test.XXXXXX") || exit 2
trap 'rm -rf "$work"' EXIT
fail=0
# case <name> <expected rc> <engine body> [note expected: yes|no]
case_() {
  local name=$1 want=$2 body=$3 note=$4
  printf '#!/bin/bash\n%s\n' "$body" > "$work/engine-$name.sh"
  chmod +x "$work/engine-$name.sh"
  local res rc
  res=$(DISPLAY=:0 GODOT="$work/engine-$name.sh" SHADERCHECK_OUT="$work/$name" "$here/run.sh" 2>&1)
  rc=$?
  local noted=no
  grep -q 'aborted at teardown' <<< "$res" && noted=yes
  if [ "$rc" = "$want" ] && [ "$noted" = "$note" ]; then echo "ok   $name: rc $rc, note $noted"
  else echo "FAIL $name: rc $rc (want $want), note $noted (want $note)"; fail=1; fi
}
case_ abort-clean 0 'echo "SHADER COMPILE CHECK: 10 forms, 0 failing, 1.0 s, peak 5 MB process"; kill -ABRT $$' yes
case_ abort-failing 1 'echo "SHADER FAIL a: x"; echo "SHADER COMPILE CHECK: 10 forms, 2 failing, 1.0 s, peak 5 MB process"; kill -ABRT $$' yes
case_ abort-no-result 134 'echo "SHADER FAIL a: x"; kill -ABRT $$' no
case_ abort-watchdog-line 134 'echo "SHADER COMPILE CHECK: watchdog, the scene did not finish"; kill -ABRT $$' no
case_ exit-clean 0 'echo "SHADER COMPILE CHECK: 10 forms, 0 failing, 1.0 s, peak 5 MB process"; exit 0' no
case_ exit-failing 1 'echo "SHADER COMPILE CHECK: 10 forms, 2 failing, 1.0 s, peak 5 MB process"; exit 1' no
case_ exit-2 2 'echo "SHADER COMPILE CHECK: 10 forms, 0 failing, 1.0 s, peak 5 MB process"; exit 2' no
[ "$fail" = 0 ] && echo "shadercheck run.sh: ok"
exit "$fail"

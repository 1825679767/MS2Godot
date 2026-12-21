#!/bin/bash
# tools/perfgate/check-trailer.sh RANGE (git rev-list syntax, e.g. origin/main..HEAD) runs two checks:
# 1. identity: every commit in RANGE must have author AND committer exactly
#    "riyukuro <68317883+riyukuro@users.noreply.github.com>" (the merge gate and the push step refuse any other).
#    Each offending commit is printed with its author and committer.
# 2. every commit in RANGE that changes tools/perfgate/baseline.json must carry a "Perf-baseline: <reason>" trailer
#    with a reason (the key matches in any case). Prints each such commit and its reason (for the reviewer to accept or not).
#    A merge whose baseline.json equals any parent's version takes an existing baseline and is skipped (printed as such);
#    a merge that makes a new baseline still needs the trailer.
# 3. every commit in RANGE with that identity must carry a Co-Authored-By trailer that git itself parses
#    (git interpret-trailers --parse on the message): a "Co-Authored-By:" line glued under prose, with no blank line
#    before it, is part of the prose and not a trailer. A commit of another identity (an outside contributor's) is left
#    to check 1. Each offending commit is printed.
# Exit codes: 0 all good; 1 a baseline commit lacks the trailer; 2 missing or bad RANGE; 3 a commit has another identity;
# 4 a commit has no parsed Co-Authored-By trailer (3 wins over 4, 4 over 1).
set -u
[ $# = 1 ] || { echo "usage: tools/perfgate/check-trailer.sh RANGE" >&2; exit 2; }
cd "$(dirname "$0")/../.." || exit 2
want="riyukuro <68317883+riyukuro@users.noreply.github.com>"
revs=$(git rev-list "$1" -- tools/perfgate/baseline.json) || { echo "perfgate: bad range: $1" >&2; exit 2; }
ident=0
sep=$(printf '\037')
idents=$(git log --format="%h%x1f%an <%ae>%x1f%cn <%ce>" "$1") || { echo "perfgate: git log failed for: $1" >&2; exit 2; }
coauthor=0
while IFS="$sep" read -r h a c; do
  [ -n "$h" ] || continue
  if [ "$a" != "$want" ] || [ "$c" != "$want" ]; then
    echo "perfgate: $h: identity is not '$want' (author '$a', committer '$c')"; ident=1
  elif ! git log -1 --format=%B "$h" | git interpret-trailers --parse | grep -qiE '^co-authored-by:[[:space:]]*[^[:space:]]'; then
    echo "perfgate: $(git log -1 --format='%h %s' "$h"): without a Co-Authored-By trailer (git interpret-trailers --parse finds none: a blank line must come before the trailer block)"; coauthor=1
  fi
done <<< "$idents"
bad=0
for c in $revs; do
  # a merge whose baseline equals one parent's takes an existing baseline (that parent's own commit carries the reason): skip it
  same=0
  parents=$(git rev-list --parents -n 1 "$c" | cut -d' ' -f2-)
  if [ "$(echo $parents | wc -w)" -gt 1 ]; then
    for p in $parents; do
      git diff --quiet "$p" "$c" -- tools/perfgate/baseline.json && { same=1; break; }
    done
  fi
  if [ $same = 1 ]; then echo "perfgate: $(git log -1 --format='%h' "$c") merge takes an existing baseline (same as parent $(git rev-parse --short "$p"))"; continue; fi
  reason=$(git log -1 --format='%(trailers:key=Perf-baseline,valueonly)' "$c" | sed '/^[[:space:]]*$/d' | head -1)
  if [ -z "$reason" ]; then echo "perfgate: $(git log -1 --format='%h %s' "$c"): changes the baseline without a Perf-baseline: trailer"; bad=1
  else echo "perfgate: $(git log -1 --format='%h' "$c") updates the baseline: $reason"; fi
done
[ $ident = 1 ] && exit 3
[ $coauthor = 1 ] && exit 4
exit $bad

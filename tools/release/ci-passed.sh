#!/bin/bash
# Checks that CI passed on a push of one commit to main; the release job of .github/workflows/client.yml runs it before a
# release started by hand is published (a release after CI starts only from such a run):
#
#   tools/release/ci-passed.sh
#
# Exit 0 when a passed run exists, 1 when there is none (CI failed, still runs, or never ran for this commit) or GitHub
# could not be asked. Environment: SHA (the full commit), GITHUB_REPOSITORY (owner/name), GH_TOKEN (may read Actions runs).
set -euo pipefail
repo=${GITHUB_REPOSITORY:?GITHUB_REPOSITORY (owner/name)}
sha=${SHA:?SHA (the full commit)}
[[ "$sha" =~ ^[0-9a-f]{40}$ ]] || { echo "ci-passed.sh: SHA must be a full commit id: $sha" >&2; exit 1; }
runs="repos/$repo/actions/workflows/ci.yml/runs?head_sha=$sha&event=push&branch=main"
passed=$(gh api "$runs&status=success" --jq .total_count) || { echo "ci-passed.sh: GitHub did not list the CI runs of $sha" >&2; exit 1; }
if [[ "$passed" =~ ^[1-9][0-9]*$ ]]; then
    echo "CI passed on $sha"
    exit 0
fi
echo "::error title=CI has not passed::No passed CI run of $sha on main, so nothing is published. When CI has passed on this commit, use \"Re-run failed jobs\" on this run: the archives are kept."
exit 1

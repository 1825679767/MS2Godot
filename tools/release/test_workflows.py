#!/usr/bin/env python3
"""Tests of the release rules in .github/workflows, without starting a workflow: python3 tools/release/test_workflows.py

The conditions are read from the workflow files and worked out here for the runs that matter (only the operators and
functions these files use). Standard library only, so CI runs it on the plain runner."""
import os
import re
import subprocess
import sys
import tempfile
import unittest

sys.dont_write_bytecode = True
HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))


def workflow(name):
    with open(os.path.join(REPO, ".github", "workflows", name), encoding="utf-8") as f:
        return f.read()


def block(text, key, indent=0):
    """The lines under `key:` at the given indent."""
    m = re.search(rf"^{' ' * indent}{re.escape(key)}:[^\n]*\n((?:{' ' * (indent + 1)}[^\n]*\n|\s*\n)*)", text, re.M)
    if not m:
        raise AssertionError(f"no {key}: block")
    return m.group(1)


def value(text, key):
    m = re.search(rf"^\s*{re.escape(key)}:\s*(.+?)\s*$", text, re.M)
    if not m:
        raise AssertionError(f"no {key}: line")
    return m.group(1)


def expression(code, context):
    """One Actions expression: && || ! == != ( ) 'text' true false format() and names from the context (unknown: '')."""
    out = []
    for m in re.finditer(r"'(?:[^']|'')*'|&&|\|\||==|!=|[!(),]|[A-Za-z_][\w.-]*|\S", code):
        t = m.group()
        if t[0] == "'":
            out.append(repr(t[1:-1].replace("''", "'")))
        elif t in ("&&", "||", "!"):
            out.append({"&&": " and ", "||": " or ", "!": " not "}[t])
        elif t in ("==", "!=", "(", ")", ","):
            out.append(t)
        elif t == "format":
            out.append("FORMAT")
        elif t in ("true", "false"):
            out.append(t.capitalize())
        elif re.match(r"[A-Za-z_]", t):
            out.append(repr(context.get(t, "")))
        else:
            raise AssertionError(f"{code}: {t} is not known to this test")
    return eval("".join(out), {"__builtins__": {}, "FORMAT": lambda f, *a: f.format(*a)})  # built from the tokens above only


def evaluate(text, context):
    """A workflow value: a single ${{ }} keeps its type, text around one makes a string."""
    whole = re.fullmatch(r"\$\{\{(.*?)\}\}", text)
    if whole:
        return expression(whole.group(1), context)
    if "${{" not in text:
        return {"true": True, "false": False}.get(text, text)
    return re.sub(r"\$\{\{(.*?)\}\}", lambda m: str(expression(m.group(1), context)), text)


class EngineWorkflow(unittest.TestCase):
    PUSH = {"github.event_name": "push", "github.ref": "refs/heads/main", "github.ref_type": "branch"}
    BY_HAND = {**PUSH, "github.event_name": "workflow_dispatch"}
    RELEASE = {**BY_HAND, "inputs.release_tag": "engine-4.8-stable-ms9"}
    TAG = {"github.event_name": "push", "github.ref": "refs/tags/engine-4.8-stable-ms9", "github.ref_type": "tag"}

    def stops(self, new, running):
        """Whether the start of one run stops the other."""
        c = block(workflow("engine.yml"), "concurrency")
        group, cancel = value(c, "group"), value(c, "cancel-in-progress")
        return evaluate(group, new) == evaluate(group, running) and bool(evaluate(cancel, new))

    def test_nothing_stops_a_running_release(self):
        for running in (self.RELEASE, self.TAG):
            for new in (self.PUSH, self.BY_HAND, self.RELEASE, self.TAG):
                with self.subTest(running=running, new=new):
                    self.assertFalse(self.stops(new, running))

    def test_a_release_does_not_stop_or_wait_for_a_build_of_main(self):
        group = value(block(workflow("engine.yml"), "concurrency"), "group")
        self.assertNotEqual(evaluate(group, self.RELEASE), evaluate(group, self.PUSH))

    def test_a_newer_push_stops_the_older_build(self):
        self.assertTrue(self.stops(self.PUSH, self.PUSH))

    def test_an_archive_that_cannot_be_made_stops_the_build(self):
        """The steps run without pipefail: "tar ... | xz" would publish an empty archive when a file is missing."""
        text = re.sub(r"\\\n\s*", "", workflow("engine.yml"))
        archives = [line for line in text.splitlines() if re.search(r"\btar\b.*-c|\bzip -r", line)]
        self.assertEqual(len(archives), 4)
        for line in archives:
            self.assertNotRegex(line, r"\|\s*(xz|$)")


class ClientWorkflow(unittest.TestCase):
    """A client release by hand needs a passed CI run of its commit."""
    SHA = "0123456789abcdef0123456789abcdef01234567"
    # answers like GitHub: how many runs of FAKE_SHA passed on a push to main, or an error
    GH = """#!/bin/bash
[ "$FAKE" != down ] || { echo "HTTP 502" >&2; exit 1; }
[ "$1 $3 $4" = "api --jq .total_count" ] || { echo "unexpected: $*" >&2; exit 2; }
case "$2" in
  "repos/o/r/actions/workflows/ci.yml/runs?head_sha=$FAKE_SHA&event=push&branch=main&status=success") echo "$FAKE" ;;
  *) echo 0 ;;
esac
"""

    def setUp(self):
        self.release = block(block(workflow("client.yml"), "jobs"), "release", 2)

    def steps(self):
        return re.split(r"^      - ", block(self.release, "steps", 4), flags=re.M)[1:]

    def release_step(self, **env):
        """Runs the shell of the release job's CI step with a stand-in gh; the exit code and the output."""
        step = [s for s in self.steps() if s.startswith("name: CI passed\n")]
        self.assertEqual(1, len(step), "the release job checks CI")
        with tempfile.TemporaryDirectory() as d:
            with open(os.path.join(d, "gh"), "w", encoding="utf-8") as f:
                f.write(self.GH)
            os.chmod(os.path.join(d, "gh"), 0o755)
            r = subprocess.run(["bash", "-e", "-c", value(step[0], "run")], cwd=REPO, capture_output=True, text=True, env={
                "PATH": d + os.pathsep + os.environ["PATH"], "GITHUB_REPOSITORY": "o/r", "SHA": self.SHA, "FAKE_SHA": self.SHA, **env})
        return r.returncode, r.stdout + r.stderr

    def test_a_release_by_hand_checks_ci_before_it_publishes(self):
        steps = self.steps()
        check = [i for i, s in enumerate(steps) if "tools/release/ci-passed.sh" in s]
        publish = [i for i, s in enumerate(steps) if "tools/release/publish.sh" in s]
        self.assertEqual((1, 1), (len(check), len(publish)))
        self.assertLess(check[0], publish[0])
        self.assertTrue(evaluate("${{" + value(steps[check[0]], "if") + "}}", {"github.event_name": "workflow_dispatch"}))
        self.assertNotIn("continue-on-error", steps[check[0]])
        self.assertNotIn("if:", steps[publish[0]])    # an if: with always() would publish after a failed check

    def test_the_publish_input_names_the_ci_condition(self):
        publish = block(block(block(block(workflow("client.yml"), "on"), "workflow_dispatch", 2), "inputs", 4), "publish", 6)
        self.assertIn("if CI passed for the commit", value(publish, "description"))

    def test_the_release_job_may_read_the_ci_runs(self):
        self.assertIn("actions: read", block(self.release, "permissions", 4))

    def test_the_named_workflow_exists_and_runs_on_main(self):
        self.assertIn("branches: [main]", block(block(workflow("ci.yml"), "on"), "push", 2))

    def test_passed_ci_lets_the_release_go_on(self):
        rc, out = self.release_step(FAKE="1")
        self.assertEqual((0, f"CI passed on {self.SHA}\n"), (rc, out))

    def test_no_passed_ci_run_stops_the_release(self):
        for env in ({"FAKE": "0"}, {"FAKE": ""}, {"FAKE": "null"}, {"FAKE": "down"}, {"FAKE": "1", "FAKE_SHA": "f" * 40},
                    {"FAKE": "1", "SHA": self.SHA[:9]}):
            with self.subTest(env=env):
                rc, out = self.release_step(**env)
                self.assertEqual(1, rc, out)


if __name__ == "__main__":
    unittest.main()

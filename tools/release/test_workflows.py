#!/usr/bin/env python3
"""Tests of the release rules in .github/workflows, without starting a workflow: python3 tools/release/test_workflows.py

The conditions are read from the workflow files and worked out here for the runs that matter (only the operators and
functions these files use). Standard library only, so CI runs it on the plain runner."""
import os
import re
import sys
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


if __name__ == "__main__":
    unittest.main()

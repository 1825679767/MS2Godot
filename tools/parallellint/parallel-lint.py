#!/usr/bin/env python3
"""parallel-lint: a test fixture that runs side by side with others must not assign a process-wide static.
Usage: python3 -I tools/parallellint/parallel-lint.py [--root DIR] [--census]   (README.md has the rules and blind spots)
Exit 0 clean, 1 on a hit, 2 on an internal error or a bad flag. Whole files, not a diff."""
import os, re, subprocess, sys

SKIP_DIRS = {"obj", "bin", ".godot", ".git", "node_modules"}
PARALLEL_ASM = re.compile(r"assembly\s*:\s*(?:NUnit\.Framework\.)?Parallelizable\s*\(\s*(?:NUnit\.Framework\.)?ParallelScope\.(?:Fixtures|All|Children|Self)\b")
NONPAR = re.compile(r"\bNonParallelizable\b|\bParallelizable\s*\(\s*(?:NUnit\.Framework\.)?ParallelScope\.None\b")
ESCAPE = re.compile(r"//\s*parallel-ok\s*:\s*\S")
CONTROL = ("if", "for", "foreach", "while", "switch", "using", "lock", "catch", "else", "try", "finally", "do", "fixed", "unsafe", "checked", "unchecked", "get", "set", "init", "add", "remove")
# process-wide state of the runtime itself: the call or the assignment is the hit
BCL = re.compile(r"\b(?:Environment\s*\.\s*SetEnvironmentVariable|Directory\s*\.\s*SetCurrentDirectory|Console\s*\.\s*Set(?:Out|Error|In)|AppContext\s*\.\s*SetSwitch"
                 r"|(?:CultureInfo\s*\.\s*)?DefaultThreadCurrentUICulture\s*=(?!=)|(?:CultureInfo\s*\.\s*)?DefaultThreadCurrentCulture\s*=(?!=)|Environment\s*\.\s*CurrentDirectory\s*=(?!=))")
TYPE_DECL = re.compile(r"\b(?:class|struct|record|interface)\s+(\w+)")
MUTATOR = re.compile(r"(?:Set|Use|Install|Override|Restore|Reset|Enable|Disable|Configure|Replace|Swap)(?=[A-Z_]|$)")   # names of static methods taken as setters
SETUPS = ("OneTimeSetUp", "OneTimeTearDown")


def strip(src):
    """Blank comments, string and char literals (keeps newlines and offsets)."""
    out = list(src); i = 0; n = len(src)
    def blank(a, b):
        for k in range(a, b):
            if out[k] != "\n": out[k] = " "
    while i < n:
        c = src[i]
        if c == "/" and src.startswith("//", i):
            j = src.find("\n", i); j = n if j < 0 else j; blank(i, j); i = j
        elif c == "/" and src.startswith("/*", i):
            j = src.find("*/", i + 2); j = n if j < 0 else j + 2; blank(i, j); i = j
        elif c == '"':
            if src.startswith('"""', i):
                q = 3
                while src.startswith('"', i + q): q += 1
                j = src.find('"' * q, i + q); j = n if j < 0 else j + q; blank(i, j); i = j; continue
            verbatim = i > 0 and src[i - 1] == "@" or (i > 1 and src[i - 1] == "$" and src[i - 2] == "@") or (i > 1 and src[i - 1] == "@" and src[i - 2] == "$")
            j = i + 1
            while j < n:
                if verbatim:
                    if src[j] == '"':
                        if src.startswith('""', j): j += 2; continue
                        break
                else:
                    if src[j] == "\\": j += 2; continue
                    if src[j] == '"' or src[j] == "\n": break
                j += 1
            blank(i, min(j + 1, n)); i = j + 1
        elif c == "'":
            m = re.match(r"'(?:\\.[^']*|[^'\\])'", src[i:i + 12])
            if m: blank(i, i + m.end()); i += m.end()
            else: i += 1
        else:
            i += 1
    return "".join(out)


class Scope:
    __slots__ = ("kind", "name", "pre", "start", "end", "parent", "bases")
    def __init__(s, kind, name, pre, start, parent):
        s.kind, s.name, s.pre, s.start, s.end, s.parent, s.bases = kind, name, pre, start, None, parent, ""


def scopes_of(text):
    """Every {..} scope as a Scope: kind type/method/block/namespace, with the statement text before its brace."""
    out = []; stack = []; last = 0
    for i, c in enumerate(text):
        if c == "{":
            pre = text[last:i]
            par = stack[-1] if stack else None
            p = no_attrs(pre.strip())
            m = TYPE_DECL.search(p)
            ip = p.split("(")[0].split()
            if m and "(" not in p.split(m.group(0))[0] and not p.endswith("=>") and not p.endswith("="):
                sc = Scope("type", m.group(1), pre, i, par)
                b = p[m.end():]
                b = re.split(r"\bwhere\b", b)[0]
                if ":" in b:
                    b = b.split(":", 1)[1]
                    if "(" in b: b = b.split(")", 1)[-1].lstrip(": ") if b.strip().startswith("(") else b
                    sc.bases = b
                elif m.group(0).startswith("record") and "(" in p:
                    after = p.split(")", 1)[-1]
                    sc.bases = after.split(":", 1)[1] if ":" in after else ""
            elif p.startswith("namespace "):
                sc = Scope("namespace", "", pre, i, par)
            elif p.endswith("=>") or p.endswith("=") or not p or p.endswith(",") or p.endswith("("):
                sc = Scope("block", "", pre, i, par)
            elif re.search(r"\)\s*(?:where\b[^)]*)?$", p) and (ip[:1] and ip[0] not in CONTROL) and not re.match(r"(?:\w+\s*\.\s*)?(?:if|for|foreach|while|switch|using|lock|catch|fixed)\b", re.sub(r"^(?:\[[^\]]*\]\s*)+", "", p)):
                inmeth = any(x.kind == "method" for x in stack)
                sc = Scope("block" if inmeth else "method", "", pre, i, par)
            else:
                sc = Scope("block", "", pre, i, par)
            stack.append(sc); out.append(sc); last = i + 1
        elif c == "}":
            if stack: stack.pop().end = i
            last = i + 1
        elif c == ";":
            last = i + 1
    for sc in out:
        if sc.end is None: sc.end = len(text)
    return out


def no_attrs(p):
    """The statement without its leading [attribute] groups (they may hold parentheses)."""
    while p.startswith("["):
        d = 0
        for k, c in enumerate(p):
            if c == "[": d += 1
            elif c == "]":
                d -= 1
                if d == 0: p = p[k + 1:].lstrip(); break
        else: break
    return p


def attrs_of(pre):
    out = []; p = pre.strip()
    while p.startswith("["):
        d = 0
        for k, c in enumerate(p):
            if c == "[": d += 1
            elif c == "]":
                d -= 1
                if d == 0: out.append(p[1:k]); p = p[k + 1:].lstrip(); break
        else: break
    return " ".join(out)


def method_name(pre):
    m = re.search(r"(\w+)\s*(?:<[^>]*>)?\s*\([^()]*(?:\([^()]*\)[^()]*)*\)\s*(?:where\b.*)?$", pre.strip())
    return m.group(1) if m else ""


def walk(root, sub):
    for dp, dn, fn in os.walk(os.path.join(root, sub)):
        dn[:] = sorted(d for d in dn if d not in SKIP_DIRS)
        for f in sorted(fn):
            if f.endswith(".cs"): yield os.path.join(dp, f)


def read(p):
    with open(p, encoding="utf-8-sig", errors="replace") as f: return f.read()


def members(text, sc):
    """The direct members of a type scope: (statement text before its body, body text or None for a `;` member)."""
    out = []; depth = 0; last = sc.start + 1; i = sc.start + 1
    while i < sc.end:
        c = text[i]
        if c == "{":
            if depth == 0:
                pre = text[last:i]
                eq = re.search(r"(?<![=!<>])=(?!=)", pre)
                if eq and not re.search(r"\)\s*$", pre.strip()) or "=>" in pre and not re.search(r"\)\s*=>", pre):
                    pass                        # `static X = new T { .. };` or a lambda body: part of the same statement
                else:
                    j = i; d = 0
                    while j < sc.end:
                        if text[j] == "{": d += 1
                        elif text[j] == "}":
                            d -= 1
                            if d == 0: break
                        j += 1
                    out.append((pre, text[i:j + 1])); last = j + 1; i = j + 1; continue
            depth += 1
        elif c == "}":
            depth -= 1
        elif c == ";" and depth == 0:
            out.append((text[last:i], None)); last = i + 1
        i += 1
    return out


def index_statics(files):
    """type name -> {member: kind}: the externally settable static members declared in the given files (fields, properties
    with a public setter, events, and static methods that assign the type's own statics). Thread- and async-local ones are left out."""
    idx = {}
    for p in files:
        text = strip(read(p))
        for sc in scopes_of(text):
            if sc.kind != "type": continue
            mem = members(text, sc); local = set(); mutable = set(); found = {}; methods = []
            for pre, body in mem:
                if not re.search(r"\bstatic\b", pre) or re.search(r"\b(?:const|extern|class|struct|interface|record|operator)\b", pre): continue
                head = pre.split("static", 1)[1]
                threadstatic = "ThreadStatic" in pre
                public = bool(re.search(r"\b(?:public|internal)\b", pre)) and not re.search(r"\bprivate\b", pre)
                if body is None:                                    # a field or event declaration, or an expression-bodied member
                    eq = re.search(r"(?<![=!<>])=(?!=)", head)
                    if re.search(r"^[^=]*=>", head) or "(" in head.split("=", 1)[0]: continue     # an expression-bodied member
                    decl = head.split("=", 1)[0]
                    names = [d.strip().split()[-1] for d in decl.split(",") if d.strip()] if "<" not in decl else [decl.split()[-1]]
                    if re.search(r"AsyncLocal|ThreadLocal", pre): local.update(names); continue
                    if threadstatic or re.search(r"\breadonly\b", pre): continue
                    kind = "event" if re.search(r"\bevent\b", pre) else "field"
                    for nm in names:
                        mutable.add(nm)
                        if public: found[nm] = kind
                elif "(" in head:                                   # a method
                    m = re.search(r"(\w+)\s*(?:<[^>]*>)?\s*\(", head)
                    if m and public: methods.append((m.group(1), body))
                elif not threadstatic:                              # a property or a custom event
                    m = re.search(r"(\w+)\s*$", head.strip())
                    if not m: continue
                    if re.search(r"\bset\s*(?:;|\{|=>)", body): mutable.add(m.group(1))   # a private setter counts for the methods below
                    if not public: continue
                    if re.search(r"\bevent\b", pre): found[m.group(1)] = ("event", body)
                    elif re.search(r"\bset\s*(?:;|\{|=>)", body) and not re.search(r"\b(?:private|protected)\s+set\b", body): found[m.group(1)] = ("property", body)
            fin = {}
            for nm, v in found.items():
                if isinstance(v, tuple):
                    if any(re.search(r"\b%s\b" % re.escape(l), v[1]) for l in local): continue
                    fin[nm] = v[0]
                else: fin[nm] = v
            for nm, body in methods:
                if MUTATOR.match(nm) and any(re.search(r"(?<![\w.])%s\s*(?:=(?![=>])|\+=|-=|\?\?=)" % re.escape(f), body) for f in mutable) and not any(re.search(r"\b%s\b" % re.escape(l), body) for l in local):
                    fin.setdefault(nm, "method")
            if fin: idx.setdefault(sc.name, {}).update(fin)
    return idx


ASSIGN = re.compile(r"(?<![\w.])(?:[A-Za-z_]\w*\s*\.\s*)*?([A-Za-z_]\w*)\s*\.\s*([A-Za-z_]\w*)\s*(?:=(?![=>])|\+=|-=|\?\?=)")


CALL = re.compile(r"(?<![\w.])(?:[A-Za-z_]\w*\s*\.\s*)*?([A-Za-z_]\w*)\s*\.\s*([A-Za-z_]\w*)\s*\(")


def lineno(text, pos): return text.count("\n", 0, pos) + 1


def lint(root, census):
    tests = os.path.join(root, "tests")
    if not os.path.isdir(tests): raise RuntimeError("no tests/ directory under " + root)
    prod = index_statics(list(walk(root, "src")) + list(walk(root, "game")))
    projects = sorted(d for d in os.listdir(tests) if os.path.isdir(os.path.join(tests, d)) and d != "Shared")
    hits = []; rows = []
    for proj in projects:
        files = list(walk(tests, proj))
        parsed = {}
        for p in files:
            raw = read(p); text = strip(raw); parsed[p] = (raw, text, scopes_of(text))
        if not any(PARALLEL_ASM.search(t) for (r, t, s) in parsed.values() if "Parallelizable" in r) and not any(PARALLEL_ASM.search(re.sub(r"//.*", "", r)) for (r, t, s) in parsed.values()):
            continue
        # types of the project (by name) for the base-class lookup of NonParallelizable; test helpers' statics
        types = {}
        for p, (raw, text, scs) in parsed.items():
            for sc in scs:
                if sc.kind == "type": types.setdefault(sc.name, []).append(sc)
        helper = index_statics(files + list(walk(tests, "Shared")))
        def serial(sc, seen=()):
            if NONPAR.search(attrs_of(sc.pre)): return True
            top = lambda t: t.parent is None or t.parent.kind == "namespace"
            part = lambda t: top(t) and re.search(r"\bpartial\b", no_attrs(t.pre.strip()))
            # an attribute on one part of a partial class holds for the class
            if part(sc) and any(NONPAR.search(attrs_of(t.pre)) for t in types[sc.name] if part(t)): return True
            for b in re.findall(r"\b(\w+)\b(?:<[^>]*>)?", sc.bases):
                if b in types and b not in seen:
                    if any(serial(t, seen + (b,)) for t in types[b]): return True
            return False
        for p, (raw, text, scs) in parsed.items():
            rl = raw.split("\n"); rel = os.path.relpath(p, root).replace(os.sep, "/")
            tys = [s for s in scs if s.kind == "type"]; meths = [s for s in scs if s.kind == "method"]
            def report(pos, what):
                ln = lineno(text, pos)
                # innermost type, outermost method inside it
                ty = None
                for t in tys:
                    if t.start < pos < t.end and (ty is None or t.start > ty.start): ty = t
                if ty is None: return
                me = None
                for m in meths:
                    if m.start < pos < m.end and ty.start < m.start and (me is None or m.start < me.start) and m.parent is ty: me = m
                mattr = attrs_of(me.pre) if me else ""
                mname = method_name(me.pre) if me else ""
                if re.search(r"\bSetUpFixture\b", attrs_of(ty.pre)): return   # runs before and after all the fixtures of its namespace, never beside them
                nonpar = serial(ty) or bool(me and NONPAR.search(mattr))
                setup = bool(me) and (any(x in mattr for x in SETUPS) or mname == ty.name)
                held = "ExclusiveFixturesAttribute.Hold" in text[ty.start:ty.end] or "ExclusiveFixtures.Hold" in text[ty.start:ty.end]
                esc = any(ESCAPE.search(rl[k]) for k in (ln - 1, ln - 2) if 0 <= k < len(rl) and (k == ln - 1 or rl[k].strip().startswith("//")))
                if esc: status = "escaped"
                elif nonpar and not (setup and not held): status = "safe"
                elif nonpar: status = "racy-setup"
                else: status = "racy"
                rows.append((rel, ln, what, status, ty.name, rl[ln - 1].strip()))
                if status.startswith("racy"): hits.append((rel, ln, what, status, ty.name))
            for m in sorted(list(ASSIGN.finditer(text)) + list(CALL.finditer(text)), key=lambda x: x.start()):
                t, mem = m.group(1), m.group(2)
                top = [x for x in tys if x.parent is None or x.parent.kind == "namespace" if x.start < m.start() < x.end]
                if top and any(x.name == t and top[0].start <= x.start < top[0].end for x in tys): continue   # the fixture's own or nested stand-in type, not the product's
                kind = prod.get(t, {}).get(mem) or helper.get(t, {}).get(mem)
                if kind == "method" and not m.group(0).endswith("("): kind = None
                if kind != "method" and m.group(0).endswith("("): kind = None
                if kind: report(m.start(), "%s.%s (static %s)" % (t, mem, kind))
            for m in BCL.finditer(text):
                report(m.start(), re.sub(r"\s+", "", m.group(0)).rstrip("=") + " (process-wide)")
    return hits, rows


def main(argv):
    root = None; census = False; a = argv[1:]
    while a:
        x = a.pop(0)
        if x == "--root" and a: root = a.pop(0)
        elif x == "--census": census = True
        else:
            sys.stderr.write("parallel-lint: bad argument %r\n" % x); return 2
    try:
        if root is None:
            root = subprocess.run(["git", "rev-parse", "--show-toplevel"], capture_output=True, text=True, cwd=os.getcwd())
            if root.returncode != 0: raise RuntimeError("not in a git repository (use --root)")
            root = root.stdout.strip()
        hits, rows = lint(root, census)
    except Exception as e:
        sys.stderr.write("parallel-lint: error: %s\n" % e); return 2
    if census:
        for r in sorted(rows): print("%s:%d\t%s\t%s\t%s" % (r[0], r[1], r[3], r[2], r[4]))
        return 0
    for rel, ln, what, status, ty in sorted(hits):
        if status == "racy":
            print("%s:%d: %s set in %s, a fixture that runs in parallel with others -> mark the fixture [NonParallelizable], make the hook per-instance, or add `// parallel-ok: <reason>`" % (rel, ln, what, ty))
        else:
            print("%s:%d: %s set in the one-time set-up or constructor of %s, which runs outside the exclusive lock -> set it in [SetUp] or hold ExclusiveFixturesAttribute.Hold()/Unhold(), or add `// parallel-ok: <reason>`" % (rel, ln, what, ty))
    if hits: return 1
    print("parallel-lint: clean")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))

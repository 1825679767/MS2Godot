#!/usr/bin/env python3
"""Fails when game code reads the environment or the command line outside the test-hook gate.

    python3 -I tools/hooks/check-test-hooks.py [--repo DIR]
    python3 -I tools/hooks/check-test-hooks.py --selftest

The release export (`-c ExportRelease`) defines neither MS2_TESTHOOKS nor MS2_DEVTOOLS. A test, perf, live-run or debug
hook must therefore sit inside `#if MS2_TESTHOOKS` (or `#if MS2_DEVTOOLS`), or read through TestHooks.Env / TestHooks.Args
(game/scripts/TestHooks.cs), whose reads are empty in the export. This lint scans game/**/*.cs (game/tests, game/devtools
and TestHooks.cs excepted) outside such blocks for
  - a call that reads or sets the environment or reads the command line (GetEnvironmentVariable(s), OS.GetEnvironment,
    OS.HasEnvironment, SetEnvironmentVariable, OS.GetCmdlineArgs, OS.GetCmdlineUserArgs, Environment.GetCommandLineArgs), and
  - a string literal that names a hook: "MS2_...", "DOTNET_..." or a "--option",
unless the file or the name is in the lists of settings a player or a packager may set (CALLS_OK, NAMES_OK below).
It also checks that the Hook and Flag lists of TestHooks.cs are the same with and without MS2_TESTHOOKS, that both export
presets leave tests/* out of the pack, and that the project file drops game/tests from the ExportRelease compile.
Exit 0 clean, 1 on a finding, 2 on a usage error.
"""
import argparse
import os
import re
import sys
import tempfile

# files that may read the environment or command line without the gate: path (from the repo root) -> the calls allowed there
CALLS_OK = {
    "game/scripts/Settings.cs": {"GetEnvironmentVariable", "GetCmdlineArgs", "GetCmdlineUserArgs"},  # the generic Get(env) of the player settings; the client's -env:<type>
    "game/scripts/Precompiled.cs": {"GetEnvironmentVariable"},       # MS2_R2R
    "game/scripts/UiCode.cs": {"GetEnvironmentVariable"},            # MS2_GC_LATENCY, MS2_GC_COMPACT_ON_LOAD
    "game/scripts/GameOptions.cs": {"GetCmdlineUserArgs"},           # --options-file, --language
    "game/net/LiveSession.cs": {"GetCmdlineArgs", "GetCmdlineUserArgs"},  # LaunchArgs: the launcher's --ticket/--ip/--port
    "game/scripts/RunFiles.cs": {"GetCmdlineArgs", "GetCmdlineUserArgs", "GetCommandLineArgs"},  # --server-start: a start with a server's own game files; its arguments go on to the next client
    "game/ui/WebHost.cs": {"GetEnvironmentVariable"},               # XDG_RUNTIME_DIR: where the page frame files go
    "game/ui/QuickSetup.cs": {"GetEnvironmentVariable"},            # SteamDeck: the quick setup preselects the pad on a Steam Deck
    "game/ui/FrontEndPadLayer.cs": {"GetEnvironmentVariable"},      # SteamDeck / SDL_ENABLE_STEAM_SCREEN_KEYBOARD: Steam asks for its on-screen keyboard
}
# names a player or a packager may set (the file's own literal reads them), allowed in any file
NAMES_OK = {
    "MS2_DATA", "MS2_NIFXML", "MS2_ANIM_BAKE", "MS2_NATIVE_POSES", "MS2_NATIVE_MESHES", "MS2_REMOTE_BAKE", "MS2_RT_SHADOWS", "MS2_RT_AO", "MS2_ANISOTROPIC", "MS2_SCREEN_AA", "MS2_FSR", "MS2_FSR_SHARPNESS", "MS2_DAY_NIGHT", "MS2_NIGHT_BRIGHTNESS", "MS2_LAMP_SHADOWS", "MS2_PATH_TRACING", "MS2_PT_RAY_RECONSTRUCTION", "MS2_PT_RR_UPSCALE", "MS2_R2R", "MS2_GC_LATENCY", "MS2_GC_COMPACT_ON_LOAD", "MS2_UICACHE",
    "--options-file", "--language", "--targetos", "--targetarch",
    "MS2_PT_EFFECT_GLOW", "MS2_DAMAGE_TEXT_SCALE", "MS2_COLOUR_BLIND", "MS2_SCREENSHOT_PNG", "MS2_SCREENSHOT_DETAILS", "MS2_SCREENSHOT_MAP_NAME", "MS2_SCREENSHOT_SHIFT_NO_UI", "MS2_AOE_TELEGRAPH_PROJECTION",
    "MS2_HDR_OUTPUT", "MS2_HDR_PEAK_NITS", "MS2_HDR_PAPER_WHITE_NITS", "MS2_UI_NATIVE_RES",
    "MS2_CAMERA_SHAKE_STRENGTH",
    "MS2_MONITOR", "MS2_REMEMBER_UTILITY_PANELS",
    "MS2_MINIMAP_TAB_TOGGLE", "MS2_MINIMAP_WHEEL_ZOOM", "MS2_WINDOW_EDGE_SNAP", "MS2_HEADPHONE_SPATIAL_AUDIO", "MS2_WINDOW_ANIMATION", "MS2_UI_SCROLL_SPEED", "MS2_PAD_PROMPT_STYLE", "MS2_PAD_DEFAULT",
    "MS2_ORIGINAL_REWARD_TOASTS", "MS2_WORLD_MAP_ZOOM_GLIDE",
    "MS2_MSGBOX_CLOSE_FADE", "MS2_MSGBOX_KEY_HINTS", "MS2_FRAME_RATE_LOSS",
    "MS2_TALK_SINGLE_CLICK", "MS2_TALK_FAST",
    "MS2_SYSTEM_CURSOR", "MS2_TOOLTIP_DELAY", "MS2_CURSOR_SIZE", "MS2_AUDIO_DEVICE", "MS2_AUDIO_MONO",
    "MS2_TTS", "MS2_TTS_NOTICES", "MS2_TTS_CHAT", "MS2_TTS_VOICE", "MS2_TTS_RATE",
    "MS2_READABLE_FONT", "MS2_TEXT_SIZE", "MS2_REDUCE_FLASHING", "MS2_REDUCE_UI_MOTION", "MS2_SCREEN_READER",
    "MS2_DISCORD_PRESENCE", "MS2_DISCORD_HIDE_MAP", "MS2_DISCORD_APP_ID", "MS2_DISCORD_LARGE_IMAGE",
    "MS2_FRAME_LIMIT", "MS2_BG_FRAME_LIMIT_ON", "MS2_BG_FRAME_LIMIT", "MS2_BG_VOLUME", "MS2_COMBAT_VOLUME", "MS2_NIGHT_MODE", "MS2_MASTER_LIMITER", "MS2_SOFT_VOLUME_STEPS", "MS2_MUSIC_SHORT_PAUSE", "MS2_OTHER_VOLUME",
    "MS2_UI_SCALE", "MS2_CAMERA_FOV", "MS2_CAMERA_ZOOM_MAX", "MS2_CAMERA_SMOOTH_COLLISION", "MS2_CAMERA_SMOOTH_FOLLOW", "MS2_CAMERA_ZOOM_NO_STOP", "MS2_CAMERA_MOUSE_SENSITIVITY", "MS2_CAMERA_MOUSE_INVERT_Y", "MS2_CAMERA_PAD_SENSITIVITY", "MS2_CAMERA_PAD_INVERT_Y", "MS2_PAD_DEAD_ZONE", "MS2_PAD_RUMBLE_STRENGTH", "MS2_HUD_MAX_ASPECT",
    "MS2_VIEW_DISTANCE", "MS2_HANDHELD_PRESET", "MS2_IDLE_FRAME_CAP",
    "MS2_PARTY_EFFECT_OPACITY", "MS2_OTHER_EFFECT_OPACITY", "MS2_PARTY_SUPPORT_ZONES",
}
SKIP = ("game/tests/", "game/devtools/", "game/scripts/TestHooks.cs")

CALL_RE = re.compile(r'\b(GetEnvironmentVariable|GetEnvironmentVariables|SetEnvironmentVariable|GetEnvironment|HasEnvironment'
                     r'|GetCmdlineArgs|GetCmdlineUserArgs|GetCommandLineArgs)\s*\(')
NAME_RE = re.compile(r'"(MS2_[A-Za-z0-9_]+|DOTNET_[A-Za-z0-9_]+|--[a-z][a-z0-9-]*)"')
GATES = ("MS2_TESTHOOKS", "MS2_DEVTOOLS")


def code_of(line):
    """The line without its // comment (string and char literals kept)."""
    out, i, n = [], 0, len(line)
    while i < n:
        c = line[i]
        if c == '"':
            j = i + 1
            while j < n and line[j] != '"':
                j += 2 if line[j] == "\\" else 1
            out.append(line[i:j + 1])
            i = j + 1
        elif c == "/" and line.startswith("//", i):
            break
        else:
            out.append(c)
            i += 1
    return "".join(out)


def gate_of(cond):
    """+1 when the #if condition holds only where a gate is defined, -1 when only where it is not, else 0."""
    c = cond.strip()
    for g in GATES:
        if re.fullmatch(r"\(?\s*" + g + r"\s*\)?", c):
            return 1
        if re.fullmatch(r"!\s*\(?\s*" + g + r"\s*\)?", c):
            return -1
    if any(g in c for g in GATES) and "&&" in c and "!" not in c:
        return 1
    return 0


def scan_text(text, rel):
    """The findings (line, message) of one file."""
    finds = []
    stack = []   # per open #if: [gate, in_else]
    for no, raw in enumerate(text.split("\n"), 1):
        s = raw.strip()
        if s.startswith("#"):
            d = s[1:].strip()
            if d.startswith("if "):
                stack.append([gate_of(d[3:]), False])
            elif d.startswith("elif ") and stack:
                stack[-1] = [gate_of(d[5:]), False]
            elif d.startswith("else") and stack:
                stack[-1][1] = True
            elif d.startswith("endif") and stack:
                stack.pop()
            continue
        if any((g == 1 and not e) or (g == -1 and e) for g, e in stack):
            continue
        code = code_of(raw)
        for m in CALL_RE.finditer(code):
            if m.group(1) not in CALLS_OK.get(rel, ()):
                finds.append((no, f"{m.group(1)}(...) outside #if MS2_TESTHOOKS (read through TestHooks.Env/Args, or gate it)"))
        for m in NAME_RE.finditer(code):
            if m.group(1) not in NAMES_OK:
                finds.append((no, f'"{m.group(1)}" outside #if MS2_TESTHOOKS (a hook name belongs in game/scripts/TestHooks.cs)'))
    if stack:
        finds.append((0, "unbalanced #if"))
    return finds


def consts_by_branch(src, cls):
    """{name: value} of the constants of `public static class <cls>` in its #if branch and in its #else branch."""
    m = re.search(r"public static class " + cls + r"\b(.*?)\n}\n", src, re.S)
    if not m:
        return None, None
    body = m.group(1)
    parts = re.split(r"(?m)^#else\s*$", body)
    tail = re.split(r"(?m)^#endif\s*$", parts[1])[0] if len(parts) > 1 else ""
    pat = re.compile(r"public const string (\w+) = ([^;]+);")
    return dict(pat.findall(parts[0])), dict(pat.findall(tail))


def check_repo(repo):
    finds = []   # (path, line, message)
    game = os.path.join(repo, "game")
    for root, dirs, files in os.walk(game):
        dirs[:] = sorted(d for d in dirs if d not in ("bin", "obj", ".godot"))
        for f in sorted(files):
            if not f.endswith(".cs"):
                continue
            path = os.path.join(root, f)
            rel = os.path.relpath(path, repo).replace(os.sep, "/")
            if rel.startswith(SKIP[0]) or rel.startswith(SKIP[1]) or rel == SKIP[2]:
                continue
            for no, msg in scan_text(open(path, encoding="utf-8-sig").read(), rel):
                finds.append((rel, no, msg))
    hooks = os.path.join(game, "scripts", "TestHooks.cs")
    src = open(hooks, encoding="utf-8-sig").read()
    for cls in ("Hook", "Flag"):
        on, off = consts_by_branch(src, cls)
        if on is None:
            finds.append(("game/scripts/TestHooks.cs", 0, f"class {cls} not found"))
            continue
        if not on:
            finds.append(("game/scripts/TestHooks.cs", 0, f"class {cls} has no constants under #if MS2_TESTHOOKS"))
        if set(on) != set(off):
            diff = sorted(set(on) ^ set(off))
            finds.append(("game/scripts/TestHooks.cs", 0, f"{cls}: the #if and #else lists differ: {', '.join(diff)}"))
        for n, v in off.items():
            if v.strip() != "null":
                finds.append(("game/scripts/TestHooks.cs", 0, f"{cls}.{n} is not null in the #else list (the release export would keep its name)"))
    for name in ("game/export_presets.cfg", "tools/release/android-preset.cfg"):
        text = open(os.path.join(os.path.dirname(os.path.abspath(game)), name), encoding="utf-8").read()
        ef = re.findall(r'(?m)^exclude_filter="([^"]*)"', text)
        nump = len(re.findall(r"(?m)^\[preset\.\d+\]$", text))
        if nump == 0 or len(ef) != nump or any("tests/*" not in [x.strip() for x in e.split(",")] for e in ef):
            finds.append((name, 0, "every export preset must list tests/* in its exclude_filter"))
    proj = open(os.path.join(game, "MS2Godot.csproj"), encoding="utf-8").read()
    if not re.search(r"""Condition="'\$\(Configuration\)' == 'ExportRelease'[^"]*"\s*>\s*<Compile Remove="tests/\*\*"\s*/>""", proj):
        finds.append(("game/MS2Godot.csproj", 0, 'ExportRelease must drop game/tests: <Compile Remove="tests/**" />'))
    if not re.search(r"""Condition="'\$\(Configuration\)' != 'ExportRelease' Or '\$\(Ms2TestHooks\)' == 'true'"[^>]*>\s*<DefineConstants>\$\(DefineConstants\);MS2_TESTHOOKS""", proj):
        finds.append(("game/MS2Godot.csproj", 0, "MS2_TESTHOOKS must be defined in every configuration except ExportRelease"))
    return finds


def run(repo, quiet=False):
    finds = check_repo(repo)
    for rel, no, msg in finds:
        print(f"{rel}:{no}: {msg}" if no else f"{rel}: {msg}")
    if not quiet:
        print(f"check-test-hooks: {len(finds)} finding(s)")
    return 1 if finds else 0


def selftest():
    bad = 0

    def expect(name, text, rel, n):
        nonlocal bad
        got = len(scan_text(text, rel))
        if got != n:
            bad += 1
            print(f"selftest FAIL {name}: {got} findings, expected {n}")

    ungated = 'var v = System.Environment.GetEnvironmentVariable("MS2_FOO");\n'
    expect("ungated read", ungated, "game/x.cs", 2)
    expect("gated read", "#if MS2_TESTHOOKS\n" + ungated + "#endif\n", "game/x.cs", 0)
    expect("gated by devtools", "#if MS2_DEVTOOLS\n" + ungated + "#endif\n", "game/x.cs", 0)
    expect("else of the gate", "#if MS2_TESTHOOKS\n#else\n" + ungated + "#endif\n", "game/x.cs", 2)
    expect("negated gate", "#if !MS2_TESTHOOKS\n" + ungated + "#endif\n", "game/x.cs", 2)
    expect("else of the negated gate", "#if !MS2_TESTHOOKS\n#else\n" + ungated + "#endif\n", "game/x.cs", 0)
    expect("nested", "#if MS2_TESTHOOKS\n#if X\n#endif\n" + ungated + "#endif\n" + ungated, "game/x.cs", 2)
    expect("comment", "// GetEnvironmentVariable(\"MS2_FOO\")\nvar a = 1; // \"--shots\"\n", "game/x.cs", 0)
    expect("flag literal", 'if (a == "--shots") b = 1;\n', "game/x.cs", 1)
    expect("slashes in a string", 'var u = "http://x"; var e = OS.GetEnvironment("A");\n', "game/x.cs", 1)
    expect("allowed file call", 'var v = System.Environment.GetEnvironmentVariable(env);\n', "game/scripts/Settings.cs", 0)
    expect("allowed name", 'Get("MS2_DATA", "data");\n', "game/x.cs", 0)
    expect("allowed call, other file", 'var v = System.Environment.GetEnvironmentVariable(env);\n', "game/x.cs", 1)
    expect("set", 'System.Environment.SetEnvironmentVariable(a, b);\n', "game/x.cs", 1)
    expect("cmdline", "var a = OS.GetCmdlineUserArgs();\n", "game/x.cs", 1)
    expect("env cmdline", "var a = System.Environment.GetCommandLineArgs();\n", "game/x.cs", 1)
    expect("env dict", "var a = System.Environment.GetEnvironmentVariables();\n", "game/x.cs", 1)
    expect("os has env", 'var a = OS.HasEnvironment("A");\n', "game/x.cs", 1)
    expect("unbalanced", "#if MS2_TESTHOOKS\n", "game/x.cs", 1)
    print("selftest: " + ("failed" if bad else "ok"))
    return 1 if bad else 0


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--repo", default=os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
    ap.add_argument("--selftest", action="store_true")
    ap.add_argument("--quiet", action="store_true")
    a = ap.parse_args()
    if a.selftest:
        return selftest()
    repo = os.path.abspath(a.repo)
    if not os.path.isfile(os.path.join(repo, "game", "scripts", "TestHooks.cs")):
        print(f"check-test-hooks: {repo} has no game/scripts/TestHooks.cs", file=sys.stderr)
        return 2
    return run(repo, a.quiet)


if __name__ == "__main__":
    sys.exit(main())

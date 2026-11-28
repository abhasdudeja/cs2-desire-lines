#!/usr/bin/env python
"""Runs every game-free test of the mod: the three C# test projects (OdCore, OdWorld, OdFlow), the OdUiHost self test, the Python wrappers and parity checks
(tests/test_*.py), and the front end's `node --test`. Needs the dotnet SDK and Node; the game is NOT needed and is never touched.

    python run_tests.py              everything
    python run_tests.py --no-node    skip the JS tests (and the bundle build)

The first `ui/` run needs `npm install` there (works offline from the npm cache). Exit code 0 only when everything passed.
"""
from __future__ import annotations

import re
import shutil
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent
DOTNET_PROJECTS = [
    ("tests/OdCore/OdCore.csproj", r"OD OK \d+", ()),
    ("tests/OdWorld/OdWorld.csproj", r"ODWORLD OK \d+", ()),
    ("tests/OdFlow/OdFlow.csproj", r"FLOW OK \d+", ()),
    ("ui/tools/OdUiHost/OdUiHost.csproj", r"ODUI OK[^\n]*", ("--selftest",)),
]


def run(cmd: list[str], cwd: Path, timeout: int = 1200) -> subprocess.CompletedProcess:
    return subprocess.run(cmd, cwd=str(cwd), capture_output=True, text=True, timeout=timeout)


# Two checks of the C# scale test measure real tick times, and a busy machine (the game running, a build) makes ordinary scheduler hiccups: a failure that is ONLY one of
# those timing checks is repeated (up to 3 runs). A real stall (like the table rehash the test once found) repeats on every run and still fails.
TIMING_CHECKS = ("no stall inside a tick", "99 % of the ticks stay within the budget")


def only_timing_failures(out: str) -> bool:
    fails = [ln for ln in out.splitlines() if ln.startswith("FAIL:")]
    return bool(fails) and all(any(t in ln for t in TIMING_CHECKS) for ln in fails)


def main() -> int:
    skip_node = "--no-node" in sys.argv
    failed: list[str] = []
    lines: list[str] = []

    if shutil.which("dotnet"):
        for proj, pattern, args in DOTNET_PROJECTS:
            retried = 0
            while True:
                r = run(["dotnet", "run", "-c", "Release", "--project", str(ROOT / proj), "--", *args], ROOT)
                m = re.search(pattern, r.stdout)
                if r.returncode == 0 and m or retried >= 2 or not only_timing_failures(r.stdout):
                    break
                retried += 1
            if r.returncode == 0 and m:
                lines.append(f"PASS  {proj}: {m.group(0)}" + (f" (a timing check passed on run {retried + 1})" if retried else ""))
            else:
                failed.append(proj)
                lines.append(f"FAIL  {proj}\n" + (r.stdout + r.stderr)[-3000:])
    else:
        failed.append("dotnet (not on PATH)")

    if sys.executable:
        r = run([sys.executable, "-m", "unittest", "discover", "-s", "tests", "-p", "test_*.py", "-v"], ROOT)
        tail = (r.stdout + r.stderr).strip().splitlines()
        summary = next((l for l in reversed(tail) if l.startswith(("OK", "FAILED"))), "no result")
        ran = next((l for l in reversed(tail) if l.startswith("Ran ")), "")
        if r.returncode == 0:
            lines.append(f"PASS  python tests/test_*.py: {ran} {summary}")
        else:
            failed.append("python tests")
            lines.append("FAIL  python tests/test_*.py\n" + "\n".join(tail[-60:]))

    ui = ROOT / "ui"
    if not skip_node:
        if shutil.which("node") and (ui / "node_modules" / "esbuild").exists():
            r = run(["node", "--test", *sorted(str(p) for p in (ui / "test").glob("*.test.js"))], ui)
            m = re.search(r"# pass (\d+)", r.stdout) or re.search(r"pass (\d+)", r.stdout)
            f = re.search(r"fail (\d+)", r.stdout)
            if r.returncode == 0:
                lines.append(f"PASS  node --test (ui/): {m.group(1) if m else '?'} passed, {f.group(1) if f else '?'} failed")
            else:
                failed.append("node tests")
                lines.append("FAIL  node --test (ui/)\n" + (r.stdout + r.stderr)[-3000:])
        else:
            failed.append("node or ui/node_modules missing (cd ui && npm install)")

    print("\n".join(lines))
    print()
    print("ALL PASSED" if not failed else "FAILED: " + ", ".join(failed))
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())

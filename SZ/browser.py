"""Run the SZ browser cases in separate local fixture processes. Never attaches to existing servers."""
import argparse
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import time

HERE = Path(__file__).resolve().parent
CASES = {p.stem for p in HERE.glob("*.cjs")}
EXTRA = {"windows-auth", "print-pdf"}
PROFILES = {"base": "--base", "approval": "--base", "no-drafts": "--no-drafts", "windows-auth": "--windows"}


def prepare(port, config, profile, logs):
    args = [sys.executable, "-X", "utf8", str(HERE / "prepare.py"), str(port), config]
    if profile:
        args.append(profile)
    if profile == "--windows":
        args.append("--base")
    fixture = json.loads(subprocess.check_output(args))
    path = logs / ("build" + profile + ".log")
    with path.open("wb") as stream:
        subprocess.run(["dotnet", "build", fixture["project"], "-c", config, "-p:NuGetAudit=false"],
                       stdout=stream, stderr=subprocess.STDOUT, check=True)
    return fixture


def free(port):
    for family, address in [(socket.AF_INET, "127.0.0.1"), (socket.AF_INET6, "::1")]:
        with socket.socket(family, socket.SOCK_STREAM) as check:
            check.bind((address, port))


def run(name, fixture, port, logs):
    free(port)
    env = dict(os.environ, ASPNETCORE_ENVIRONMENT="Development", DOTNET_ENVIRONMENT="Development",
               SZ_TEST_PORT=str(port))
    out = logs / (name + "-host.log")
    with out.open("wb") as stream:
        process = subprocess.Popen([fixture["exe"]], cwd=fixture["directory"], env=env, stdout=stream,
                                   stderr=subprocess.STDOUT, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        try:
            for _ in range(120):
                if process.poll() is not None:
                    raise RuntimeError(f"Fixture exited. See {out}")
                if b"Now listening on:" in out.read_bytes():
                    break
                time.sleep(0.1)
            else:
                raise TimeoutError(f"Fixture did not bind. See {out}")
            suffix = ".js" if name in EXTRA else ".cjs"
            command = ["node", str(HERE / (name + suffix))]
            if name == "layout":
                command.append(str(logs))
            with (logs / (name + ".log")).open("wb") as trace:
                result = subprocess.run(command, env=env, stdout=trace, stderr=subprocess.STDOUT, timeout=300)
        finally:
            if process.poll() is None:
                process.terminate()
            process.wait(timeout=12)
    return result.returncode == 0 and b"Unhandled exception" not in out.read_bytes()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("names", nargs="*", help="Local scenarios. Explicit extras: windows-auth, print-pdf.")
    parser.add_argument("--port", type=int, default=15573)
    parser.add_argument("--configuration", choices=["Debug", "Release"], default="Release")
    options = parser.parse_args()
    if not 1024 <= options.port <= 65535 or set(options.names) - CASES - EXTRA:
        parser.error("Choose a local unprivileged port and test file names without extensions.")
    names = list(dict.fromkeys(options.names)) or sorted(CASES)
    free(options.port)
    logs = Path(tempfile.mkdtemp(prefix="SZ-evidence-"))
    print(logs, flush=True)
    builds = {}
    failed = []
    for name in names:
        profile = PROFILES.get(name, "")
        if profile not in builds:
            builds[profile] = prepare(options.port, options.configuration, profile, logs)
        ok = run(name, builds[profile], options.port, logs)
        print("PASS" if ok else "FAIL", name, flush=True)
        if not ok:
            failed.append(name)
    print(f"{len(names) - len(failed)}/{len(names)}", " ".join(failed))
    return int(bool(failed))


if __name__ == "__main__":
    sys.exit(main())

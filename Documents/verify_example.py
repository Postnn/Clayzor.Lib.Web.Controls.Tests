"""Два запуска по одним и тем же зафиксированным исходникам в отдельной временной папке."""
import hashlib
from pathlib import Path
import subprocess
import tempfile
import xml.etree.ElementTree as ET
import zipfile

root = Path(__file__).resolve().parents[3]
tests = Path(__file__).resolve().parents[1].relative_to(root)
example = "Documents/Example/"
modules = sorted(p.relative_to(root) for p in (root / "src").iterdir()
                 if p.is_dir() and (p / ".git").exists())


def git(folder, *args):
    return subprocess.check_output(["git", "-C", str(root / folder), *args], text=True, encoding="utf-8").strip()


def snapshot(sandbox):
    digest = hashlib.sha256()
    count = 0
    for module in [*modules, tests]:
        for path in sorted((sandbox / module).rglob("*")):
            relative = path.relative_to(sandbox)
            if not path.is_file() or {"bin", "obj"}.intersection(relative.parts):
                continue
            if relative.is_relative_to(tests / example):
                continue
            count += 1
            digest.update(relative.as_posix().encode("utf-8"))
            digest.update(b"\0")
            digest.update(hashlib.sha256(path.read_bytes()).digest())
    return count, digest.hexdigest()


def run(sandbox, stage):
    trx = sandbox / f"{stage}.trx"
    pattern = "(FullyQualifiedName~Vacation|FullyQualifiedName~WorkOrder)&FullyQualifiedName!~Browser"
    subprocess.run(["dotnet", "test", str(tests), "-c", "Release", "-m:2", "-nr:false", "--filter", pattern,
                    "--logger", "trx;LogFileName=" + trx.name, "--results-directory", str(sandbox)],
                   cwd=sandbox, check=True)
    results = ET.parse(trx).findall(".//{*}UnitTestResult")
    names = sorted(row.attrib["testName"] for row in results)
    if not names or any(row.attrib["outcome"] != "Passed" for row in results):
        raise RuntimeError(f"Неполный прогон {stage}")
    return names


def check():
    if not modules:
        raise RuntimeError("Инициализируйте сабмодули")
    with tempfile.TemporaryDirectory(prefix="DV18-") as directory:
        sandbox = Path(directory).resolve()
        target = sandbox / "Directory.Build.targets"
        target.write_bytes((root / target.name).read_bytes())
        for module in [*modules, tests]:
            sha = git(module, "rev-parse", "HEAD")
            print(module, sha, flush=True)
            package = sandbox / (module.name + ".zip")
            git(module, "archive", "--format=zip", "-o", str(package), sha)
            with zipfile.ZipFile(package) as archive:
                for path in archive.namelist():
                    if module == tests and path.startswith(example):
                        continue
                    archive.extract(path, sandbox / module)
        before = snapshot(sandbox)
        initial = run(sandbox, "without")
        with zipfile.ZipFile(sandbox / (tests.name + ".zip")) as archive:
            added = [name for name in archive.namelist() if name.startswith(example) and not name.endswith("/")]
            for name in added:
                archive.extract(name, sandbox / tests)
        final = run(sandbox, "with")
        after = snapshot(sandbox)
        work = [name for name in final if ".Documents.Example." in name]
        if (not work or any("WorkOrder" in name for name in initial)
                or [name for name in final if name not in work] != initial or before != after):
            raise RuntimeError("Изменились старые проверки или исходники вне примера")
        print(f"DV18 without={len(initial)} with={len(final)} example={len(work)} files={len(added)}")
        print("Before", *before)
        print("After", *after)


if __name__ == "__main__":
    check()

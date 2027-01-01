"""Run the handbook profiles with live VSTest events and quiet server logs."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import sys
import time
import uuid
from xml.etree import ElementTree

import coverage_report

HERE = Path(__file__).resolve().parent
# Each profile needs its own staged mods for --no-build after discovery.
PROFILES = {
    "core": (["-c", "Debug"], ""),
    "extras": (["-c", "Release", "-p:ScenarioExtras=true"],
               "FullyQualifiedName~AddonScenarios|FullyQualifiedName~TrainScenarios"),
    "wood": (["-c", "Wood", "-p:ScenarioWood=true"], "FullyQualifiedName~WoodScenarios"),
}
TEST = ["dotnet", "test", "SignalsLink.Scenarios.csproj", "-m:1",
        "-p:SkipModPublish=true", "-p:SkipPublishCopy=true", "-p:UseSharedCompilation=false"]


class Progress:
    def __init__(self):
        self.started = time.monotonic()
        self.done = self.total = 0
        self.current = ""
        self.tty = sys.stdout.isatty()

    def line(self, status, name, transient=False):
        minutes, seconds = divmod(int(time.monotonic() - self.started), 60)
        fraction = min(self.done / self.total, 1)
        width = max(1, shutil.get_terminal_size().columns - 1) if self.tty else None
        size = 8 if width and width < 110 else 16
        n = int(fraction * size)
        prefix = (f"[{'#' * n}{'-' * (size - n)}] {int(fraction * 100):3}% "
                  f"{self.done:3}/{self.total}  {minutes:02}:{seconds:02}  {status:<16}")
        if width:
            if len(prefix + name) > width and " · " in name:
                name = name.partition(" · ")[2]
            if len(prefix + name) > width and '(id: "' in name:
                title, _, params = name.partition('(id: "')
                name = params.partition('"')[0] + " · " + title
            text = prefix + name
            if len(text) > width:
                text = text[:width-1] + "…"
            print("\r" + text.ljust(width), end="" if transient else "\n", flush=True)
        elif not transient:
            print(prefix + name)

    def event(self, line):
        kind, _, value = line.partition(" ")
        if kind == "@@AtlasStart":
            self.current = value
        elif kind == "@@AtlasEnd":
            outcome, ms = value.split()
            self.done += 1
            status = {"Passed": "OK", "Failed": "CHYBA", "Skipped": "SKIP"}.get(outcome, outcome)
            self.line(f"{status:<6} {int(ms)/1000:5.2f} s", self.current)
            self.current = ""


def execute(command, folder, profile, progress):
    events = folder / (profile + ".events")
    events.touch()
    env = dict(os.environ, SIGNALSLINK_PROGRESS=str(events), VSTEST_TESTHOST_SHUTDOWN_TIMEOUT="30000")
    args = command + ["--no-build", "--settings", "terminal.runsettings",
                      "--results-directory", str(folder), "--logger", f"trx;LogFileName={profile}.trx"]
    with (folder / (profile + ".log")).open("wb") as log, events.open("rb") as stream:
        with subprocess.Popen(args, cwd=HERE, stdout=log, stderr=subprocess.STDOUT, env=env) as proc:
            pending = b""
            try:
                while True:
                    code = proc.poll()
                    *lines, pending = (pending + stream.read()).split(b"\n")
                    for line in lines:
                        progress.event(line.decode("utf-8"))
                    if code is not None:
                        if progress.tty:
                            print("\r" + " " * (shutil.get_terminal_size().columns - 1) + "\r", end="")
                        progress.current = ""
                        return code
                    progress.line("Běží", progress.current or profile, transient=True)
                    time.sleep(.15)
            except KeyboardInterrupt:
                if proc.poll() is None:
                    proc.terminate()
                raise


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--core-only", action="store_true")
    cli.add_argument("--filter", default="")
    args = cli.parse_args()
    folder = HERE / "obj/runs" / uuid.uuid4().hex
    folder.mkdir(parents=True)
    progress = Progress()
    plan, reports, issues = {}, [], []
    print("Atlas  ·  Sestavení a vyhledání testů")
    for profile, (options, selector) in PROFILES.items():
        if args.core_only and profile != "core":
            continue
        command = TEST + options
        filters = [f"({s})" for s in (selector, args.filter) if s]
        if filters:
            command += ["--filter", "&".join(filters)]
        listing = folder / (profile + ".list.log")
        print(f"  {profile:<8}", end="", flush=True)
        with listing.open("wb") as log:
            result = subprocess.run(command + ["--list-tests"], cwd=HERE, stdout=log, stderr=subprocess.STDOUT)
        lines = listing.read_text(encoding="utf-8", errors="replace").splitlines()
        count = sum(line.startswith("    ") for line in lines)
        if result.returncode or (not count and not args.filter):
            issues.append(f"{profile} · sestavení nebo vyhledání testů selhalo")
            print("CHYBA  " + listing.as_uri())
        else:
            print(count)
            if count:
                plan[profile] = command, count
                progress.total += count

    for profile, (command, count) in plan.items():
        print(f"\nAtlas  ·  {profile}  ·  {count}")
        before = progress.done
        code = execute(command, folder, profile, progress)
        if code:
            issues.append(f"{profile} · dotnet test ({code})")
            print("CHYBA  " + (folder / (profile + ".log")).as_uri())
        trx = folder / (profile + ".trx")
        try:
            actual = len(ElementTree.parse(trx).findall(".//{*}UnitTestResult"))
        except (OSError, ElementTree.ParseError):
            issues.append(f"{profile} · chybí platný soubor TRX")
            continue
        if actual != count:
            issues.append(f"{profile} · nalezeno {count} testů, v TRX je {actual}")
        if progress.done - before != actual:
            print(f"{profile} · neúplný živý výpis, výsledek načten z TRX")
            progress.done = before + actual
        if actual:
            reports.append(trx)

    print("\nLogy  " + folder.as_uri())
    if not reports:
        print(*issues, "Žádné výsledky pro HTML report.", sep="\n")
        return 1
    full = not (args.core_only or args.filter)
    html, ok = coverage_report.render(reports, full, issues)
    report = folder / "handbook.html"
    report.write_text(html, encoding="utf-8")
    if full:
        shutil.copyfile(report, HERE / "obj/handbook.html")
    link = report.as_uri()
    if progress.tty and (os.getenv("WT_SESSION") or os.getenv("TERM_PROGRAM") == "vscode"):
        link = f"\033]8;;{link}\033\\{link}\033]8;;\033\\"
    print("\nPodrobný HTML report  " + link)
    return 0 if ok else 1


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    try:
        sys.exit(main())
    except KeyboardInterrupt:
        sys.exit(130)

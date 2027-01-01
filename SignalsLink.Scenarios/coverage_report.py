"""Compare live Czech handbook pages with one or more Atlas TRX files."""
import argparse
import hashlib
import json
import re
from collections import Counter, defaultdict
from datetime import datetime
from html.parser import HTMLParser
from pathlib import Path
from xml.etree import ElementTree

from report_labels import PROFILES, describe

HERE = Path(__file__).resolve().parent


class Sections(HTMLParser):
    def __init__(self):
        super().__init__()
        self.stack = [""]
        self.titles = {"": "Úvod stránky"}
        self.codes = defaultdict(list)
        self.example = None

    def handle_starttag(self, tag, attrs):
        if tag == "sl-fold":
            attrs = dict(attrs)
            section = attrs["id"]
            if section in self.titles:
                raise ValueError(f"Duplicate fold {section}")
            self.stack.append(section)
            self.titles[section] = attrs["title"]
        elif tag == "sl-code":
            self.example = []
        elif tag == "br" and self.example is not None:
            self.example.append("\n")

    def handle_data(self, data):
        if self.example is not None:
            self.example.append(data)

    def handle_endtag(self, tag):
        if tag == "sl-fold":
            self.stack.pop()
        elif tag == "sl-code":
            text = "\n".join(line.strip() for line in "".join(self.example).splitlines())
            self.codes[self.stack[-1]].append(text.strip())
            self.example = None



MARKER = re.compile(r"(SYNTAX|PROBE|HANDBOOK) (\S+) (\S+) (\d+) ([0-9A-F]{64})")


def timestamp(value):
    # TRX writes seven fractional digits. Python 3.10 accepts six.
    return datetime.fromisoformat(re.sub(r"(\.\d{6})\d+", r"\1", value.replace("Z", "+00:00")))


def seconds(value):
    hours, minutes, secs = value.split(":")
    days, _, hours = hours.rpartition(".")
    return (int(days or 0) * 24 + int(hours)) * 3600 + int(minutes) * 60 + float(secs)


def elapsed(value):
    minutes, secs = divmod(round(value), 60)
    return f"{minutes} min {secs:02} s"


def read_run(path, cases, links, problems):
    root = ElementTree.parse(path)
    times = root.find("{*}Times")
    start, finish = (timestamp(times.get(k)) for k in ("start", "finish"))
    profile = PROFILES.get(path.stem, path.stem)
    methods = {}
    for test in root.iterfind(".//{*}UnitTest"):
        method = test.find("{*}TestMethod")
        if method is not None:
            methods[test.get("id")] = method.get("className", "") + "." + method.get("name", "")
    first = len(cases)
    for result in root.iterfind(".//{*}UnitTestResult"):
        display = result.get("testName")
        name = display
        if " · " in display.partition("(")[0] and result.get("testId") in methods:
            _, sep, args = display.partition("(")
            name = methods[result.get("testId")] + sep + args
        area, title, params = describe(name)
        if " · " in display.partition("(")[0]:
            area, title = display.partition("(")[0].split(" · ", 1)
        output = result.findtext("{*}Output/{*}StdOut") or ""
        records = MARKER.findall(output)
        for level, page, section, index, digest in records:
            links[page, section, int(index)].append((len(cases), digest, level))
        error = "\n".join(result.findtext(".//{*}" + field) or "" for field in ("Message", "StackTrace"))
        cases.append(dict(name=name, title=title, params=params, area=area, profile=profile,
                          outcome=result.get("outcome", "Unknown"), error=error.strip(),
                          duration=seconds(result.get("duration", "00:00:00")),
                          syntax=".ExampleSyntaxTests." in name, papers=[]))
    batch = cases[first:]
    status = root.find("{*}ResultSummary").get("outcome")
    if not batch or status not in {"Completed", "Passed"}:
        problems.append(f"{profile} · {status} · {len(batch)} testů")
    return dict(name=profile, start=start, finish=finish, duration=(finish-start).total_seconds(),
                **totals(batch))


def totals(cases):
    counts = Counter(t["outcome"] for t in cases)
    return dict(total=len(cases), passed=counts["Passed"], failed=counts["Failed"],
                other=len(cases)-counts["Passed"]-counts["Failed"])


def handbook(cases, links):
    pages = syntax = 0
    rows = []
    counts = Counter()
    for path in sorted(HERE.parent.glob("Signals*/assets/*/lang/cs.json")):
        mod = path.parents[3].name
        for key, text in json.loads(path.read_text(encoding="utf-8-sig")).items():
            if not re.search(r"handbooktext-|usageinfo-.*-text$", key) and not re.search("<sl-(fold|code)", text):
                continue
            pages += 1
            digest = hashlib.sha256(text.encode()).hexdigest().upper()
            parser = Sections()
            parser.feed(text)
            parser.close()
            if sum(map(len, parser.codes.values())) != text.count("<sl-code"):
                raise ValueError(f"Unparsed examples in {key}")
            for section, title in parser.titles.items():
                for index, code in enumerate(parser.codes[section] or [None], 1):
                    tests = links.pop((key, section, index), [])
                    status = "Postup"
                    if code is not None:
                        syntax += any(h == digest and level == "SYNTAX" and cases[i]["outcome"] == "Passed"
                                      for i, h, level in tests)
                        levels = {level for _, _, level in tests}
                        if any(h != digest for _, h, _ in tests):
                            status = "Změněno"
                        elif any(cases[i]["outcome"] != "Passed" for i, _, _ in tests):
                            status = "Selhalo"
                        elif "HANDBOOK" in levels:
                            status = "Prošlo"
                        elif "PROBE" in levels:
                            status = "Částečně"
                        else:
                            status = "Jen syntaxe" if tests else "Chybí test"
                        counts[status] += 1
                    ids = sorted({i for i, _, _ in tests})
                    for i in ids:
                        cases[i]["papers"].append(len(rows))
                    rows.append(dict(mod=mod, key=key, title=title, section=f"{section}/{index}" if section else "",
                                     code=code, status=status, tests=ids))
    return dict(pages=pages, syntax=syntax, papers=rows, counts=counts, examples=counts.total())


def render(files, require_all=False, problems=()):
    cases, links, issues = [], defaultdict(list), list(problems)
    profiles = [read_run(path, cases, links, issues) for path in files]
    book = handbook(cases, links)
    for key in links:
        issues.append("Neznámý příklad · " + " / ".join(map(str, key)))
    start = min(p.pop("start") for p in profiles)
    end = max(p.pop("finish") for p in profiles)
    duration = elapsed((end-start).total_seconds())
    total = totals(cases)
    atlas = totals([t for t in cases if not t["syntax"]])
    parser = totals([t for t in cases if t["syntax"]])
    covered = book["counts"]["Prošlo"]
    complete = book["examples"] > 0 and book["examples"] == covered == book["syntax"]
    if require_all and not complete:
        issues.append("Chybí platné výsledky pro úplné pokrytí nápovědy.")
    ok = not issues and total["total"] == total["passed"]
    data = dict(**book, cases=cases, profiles=profiles, issues=issues, ok=ok, complete=complete,
                total=total, atlas=atlas, parser=parser, duration=duration,
                date=start.strftime("%d. %m. %Y · %H:%M:%S"))
    print("\nSIGNALSLINK   /   SOUHRN VŠECH BĚHŮ    ·   " + duration)
    print(f"{'Profil':<26}{'Celkem':>8}{'Prošlo':>9}{'Selhalo':>10}{'Ostatní':>10}{'Čas':>14}")
    for p in profiles + [dict(name="CELKEM", **total)]:
        time = elapsed(p["duration"]) if "duration" in p else duration
        print(f"{p['name']:<26}{p['total']:>8}{p['passed']:>9}{p['failed']:>10}{p['other']:>10}{time:>14}")
    print(f"\nHerní scénáře Atlas  {atlas['passed']}/{atlas['total']}   ·   Kontroly syntaxe  {parser['passed']}/{parser['total']}")
    print(f"Ověřené příklady     {covered}/{book['examples']}   ·   Stránky nápovědy  {book['pages']}")
    if not complete:
        print("   " + " · ".join(f"{key} {count}" for key, count in book["counts"].items() if key != "Prošlo"))
    for area, n in sorted(Counter(t["area"] for t in cases if not t["syntax"]).items()):
        print(f"  {n:>3}  {area}")
    for case in cases:
        if case["outcome"] != "Passed":
            print(case["outcome"], case["name"])
    for issue in issues:
        print(issue)
    template = (HERE / "report.html").read_text(encoding="utf-8-sig")
    payload = json.dumps(data, ensure_ascii=False, separators=(",", ":")).replace("<", "\\u003c")
    return template.replace("@DATA@", payload), ok


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("trx", type=Path, nargs="*", default=[HERE / "obj/handbook.trx"])
    cli.add_argument("-o", type=Path, default=HERE / "obj/handbook.html")
    cli.add_argument("--require-all", action="store_true")
    cli.add_argument("--problem", action="append", default=[])
    args = cli.parse_args()
    html, ok = render(args.trx, args.require_all, args.problem)
    args.o.write_text(html, encoding="utf-8")
    print("\nInteraktivní přehled  " + args.o.resolve().as_uri())
    if not ok:
        raise SystemExit(1)

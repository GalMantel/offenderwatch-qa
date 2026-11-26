"""
QA Dashboard generator - OffenderWatch testing phase.

Reads REAL results and writes reports/dashboard.html:
  docs/test_cases.csv   -> execution status + requirement coverage   (Part 1/2)
  docs/bugs.csv         -> defects by severity and by status          (Part 2)
  reports/junit.xml     -> latest automation run                      (Part 3)
  tests/**/*.py         -> which test cases are automated (TC-xx in each test's docstring)

Usage:  python generate_dashboard.py [--env "Gal instance"]
Run it after every pytest run and the dashboard is up to date.
"""
import argparse
import csv
import html
import re
import xml.etree.ElementTree as ET
from collections import Counter, defaultdict
from datetime import datetime
from pathlib import Path

ROOT = Path(__file__).resolve().parent
TEST_CASES = ROOT / "docs" / "test_cases.csv"
BUGS = ROOT / "docs" / "bugs.csv"
JUNIT = ROOT / "reports" / "junit.xml"
OUTPUT = ROOT / "reports" / "dashboard.html"

REQUIREMENTS = {
    "FR-01": "Offender list paging & sorting",
    "FR-02": "Search (partial, case-insensitive)",
    "FR-03": "Create offender + validation",
    "FR-04": "Edit offender keeps unchanged values",
    "FR-05": "Delete offender + trail data",
    "FR-06": "Dates shown DD/MM/YYYY = stored",
    "FR-07": "Trail chronological (table + map)",
    "FR-08": "Map point shows its data",
    "FR-09": "Latest reading = newest point",
    "FR-10": "Add location + validation",
    "FR-11": "Top-bar totals accurate",
    "API-01": "List: search & paging metadata",
    "API-02": "Status codes 404 / 201 / 204",
    "API-03": "API validation returns 400",
    "API-04": "Trail endpoint chronological",
    "API-05": "Stats consistent with data",
}
SEVERITIES = ["Critical", "High", "Medium", "Low"]
BUG_STATUSES = ["Open", "Fixed", "Retest", "Closed"]
REQ_PATTERN = re.compile(r"(?:FR|API)-\d{2}")


# ---------------------------------------------------------------- readers
def read_csv(path):
    with open(path, encoding="utf-8-sig", newline="") as f:  # utf-8-sig strips Excel's BOM
        return [{k.strip(): (v or "").strip() for k, v in row.items() if k} for row in csv.DictReader(f)]


def normalise_status(value):
    value = value.lower().replace("-", " ").strip()
    if value.startswith("pass"):
        return "Passed"
    if value.startswith("fail"):
        return "Failed"
    if value.startswith("block"):
        return "Blocked"
    return "Not run"


def automated_test_cases():
    """Map each pytest function to the TC ids in its docstring, e.g. 'TC-38..TC-41 | FR-10'."""
    mapping = {}
    pattern = re.compile(r'def (test_\w+)\(.*?\):\s*"""(.*?)"""', re.S)
    for file in (ROOT / "tests").rglob("test_*.py"):
        for name, doc in pattern.findall(file.read_text(encoding="utf-8")):
            ids = set()
            for m in re.finditer(r"TC-(\d+)(?:\s*\.\.\s*TC-(\d+))?", doc.split("|")[0]):
                start, end = int(m.group(1)), int(m.group(2) or m.group(1))
                ids.update(f"TC-{n:02d}" for n in range(start, end + 1))
            mapping[name] = ids
    return mapping


def read_junit():
    """Return (list of results, run info). Result kinds: passed / xfail / failed / xpass / skipped."""
    if not JUNIT.exists():
        return [], None
    root = ET.parse(JUNIT).getroot()
    suites = [root] if root.tag == "testsuite" else root.findall("testsuite")
    results, duration, timestamp = [], 0.0, ""
    for suite in suites:
        duration += float(suite.get("time", 0))
        timestamp = timestamp or suite.get("timestamp", "")
        for case in suite.iter("testcase"):
            failure = case.find("failure")
            if failure is None:
                failure = case.find("error")
            skipped = case.find("skipped")
            if failure is not None:
                kind = "xpass" if "XPASS" in (failure.get("message") or "") else "failed"
                message = failure.get("message", "")
            elif skipped is not None:
                kind = "xfail" if skipped.get("type") == "pytest.xfail" else "skipped"
                message = skipped.get("message", "")
            else:
                kind, message = "passed", ""
            results.append({
                "name": case.get("name"),
                "function": case.get("name").split("[")[0],
                "file": case.get("classname", ""),
                "kind": kind,
                "message": message,
            })
    return results, {"duration": duration, "timestamp": timestamp}


# ---------------------------------------------------------------- html helpers
def esc(text):
    return html.escape(str(text))


STATUS_PILL = {
    # kind: (css class, icon, label) - colour is never the only signal: icon + label always present
    "Passed": ("good", "✓", "Passed"),
    "Failed": ("critical", "✕", "Failed"),
    "Blocked": ("serious", "!", "Blocked"),
    "Not run": ("neutral", "–", "Not run"),
    "Pass": ("good", "✓", "Pass"),
    "Fail": ("critical", "✕", "Fail"),
    "Partial": ("serious", "!", "Incomplete"),
    "Not covered": ("neutral", "–", "Not covered"),
    "passed": ("good", "✓", "Passed"),
    "xfail": ("warning", "◆", "Known bug (xfail)"),
    "failed": ("critical", "✕", "Unexpected failure"),
    "xpass": ("serious", "↑", "XPASS – bug fixed?"),
    "skipped": ("neutral", "–", "Skipped"),
}


def pill(kind):
    css, icon, label = STATUS_PILL[kind]
    return f'<span class="pill {css}"><span aria-hidden="true">{icon}</span> {esc(label)}</span>'


def tile(label, value, note=""):
    return (f'<div class="tile"><div class="tile-label">{esc(label)}</div>'
            f'<div class="tile-value">{esc(value)}</div><div class="tile-note">{esc(note)}</div></div>')


def bar_rows(counts, order, total):
    rows = []
    for key in order:
        value = counts.get(key, 0)
        width = 0 if total == 0 else value / total * 100
        rows.append(
            f'<div class="bar-row" title="{esc(key)}: {value} of {total}">'
            f'<span class="bar-label">{esc(key)}</span>'
            f'<span class="bar-track"><span class="bar" style="width:{width:.1f}%"></span></span>'
            f'<span class="bar-value">{value}</span></div>')
    return "".join(rows)


# ---------------------------------------------------------------- build
def build(env_label):
    test_cases = read_csv(TEST_CASES)
    bugs = read_csv(BUGS)
    results, run = read_junit()
    test_to_tcs = automated_test_cases()

    for tc in test_cases:
        tc["status"] = normalise_status(tc.get("Status", ""))
        tc["reqs"] = REQ_PATTERN.findall(tc.get("Requirement", ""))

    # 1. execution status
    status_counts = Counter(tc["status"] for tc in test_cases)
    total = len(test_cases)
    executed = status_counts["Passed"] + status_counts["Failed"]
    pass_rate = f"{status_counts['Passed'] / executed:.0%}" if executed else "–"

    # 2. requirement coverage
    bugs_by_req = defaultdict(list)
    for bug in bugs:
        for req in REQ_PATTERN.findall(bug.get("Requirement", "")):
            bugs_by_req[req].append(bug)
    coverage = []
    for req, title in REQUIREMENTS.items():
        tcs = [tc for tc in test_cases if req in tc["reqs"]]
        c = Counter(tc["status"] for tc in tcs)
        if not tcs:
            state = "Not covered"
        elif c["Failed"]:
            state = "Fail"
        elif c["Passed"] == len(tcs):
            state = "Pass"
        else:
            state = "Partial"
        open_bugs = [b["ID"] for b in bugs_by_req[req] if b.get("Status", "Open") != "Closed"]
        coverage.append((req, title, len(tcs), c["Passed"], c["Failed"], state, open_bugs))
    req_states = Counter(row[5] for row in coverage)

    # 3. defects
    sev_counts = Counter(b.get("Severity", "") for b in bugs)
    bug_status_counts = Counter(b.get("Status", "Open") for b in bugs)
    unresolved = [b for b in bugs if b.get("Status", "Open") != "Closed"]
    blocking = Counter(b["Severity"] for b in unresolved if b.get("Severity") in ("Critical", "High"))

    # 4. automation
    automated_tc_ids = set().union(*test_to_tcs.values()) if test_to_tcs else set()
    known_ids = {tc["ID"] for tc in test_cases}
    automated_count = len(automated_tc_ids & known_ids)
    run_counts = Counter(r["kind"] for r in results)
    unexpected = run_counts["failed"] + run_counts["xpass"]

    # 5. verdict
    reasons = []
    if blocking["Critical"]:
        reasons.append(f"{blocking['Critical']} Critical")
    if blocking["High"]:
        reasons.append(f"{blocking['High']} High")
    if reasons or req_states["Fail"] or unexpected:
        parts = []
        if reasons:
            parts.append(f"{' and '.join(reasons)} defects unresolved")
        if req_states["Fail"]:
            parts.append(f"{req_states['Fail']} of {len(REQUIREMENTS)} requirements failing")
        if unexpected:
            parts.append(f"{unexpected} unexpected automation result(s) to investigate")
        verdict, verdict_css = "NO-GO", "critical"
        verdict_text = "Do not release: " + "; ".join(parts) + "."
    else:
        verdict, verdict_css = "GO", "good"
        verdict_text = "All requirements pass, no Critical/High defects open, automation clean."

    run_time = ""
    if run and run["timestamp"]:
        try:
            run_time = datetime.fromisoformat(run["timestamp"]).strftime("%d/%m/%Y %H:%M")
        except ValueError:
            run_time = run["timestamp"]

    # ------------------------------------------------------------ html
    coverage_rows = "".join(
        f"<tr><td><b>{req}</b></td><td>{esc(title)}</td><td class='num'>{n}</td>"
        f"<td class='num'>{p}</td><td class='num'>{f}</td><td>{pill(state)}</td>"
        f"<td>{esc(', '.join(b) or '—')}</td></tr>"
        for req, title, n, p, f, state, b in coverage)

    bug_rows = "".join(
        f"<tr><td><b>{esc(b['ID'])}</b></td><td>{esc(b.get('Title',''))}</td><td>{esc(b.get('Severity',''))}</td>"
        f"<td>{esc(b.get('Requirement',''))}</td><td>{esc(b.get('Layer',''))}</td><td>{esc(b.get('Status',''))}</td></tr>"
        for b in sorted(bugs, key=lambda b: (SEVERITIES.index(b["Severity"]) if b.get("Severity") in SEVERITIES else 9, b["ID"])))

    result_rows = "".join(
        f"<tr><td><code>{esc(r['name'])}</code></td>"
        f"<td>{esc(', '.join(sorted(test_to_tcs.get(r['function'], []))) or '—')}</td>"
        f"<td>{pill(r['kind'])}</td><td>{esc(r['message'][:90])}</td></tr>"
        for r in sorted(results, key=lambda r: ["failed", "xpass", "xfail", "passed", "skipped"].index(r["kind"])))

    run_block = (
        f"<p class='muted'>Latest run: {esc(run_time)} · {len(results)} automated checks · {run['duration']:.0f}s</p>"
        if run else "<p class='muted'>No automation run found (reports/junit.xml missing).</p>")

    return f"""<!DOCTYPE html>
<html lang="en"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>OffenderWatch – QA Dashboard</title>
<style>
  :root {{ --surface:#ffffff; --panel:#f6f6f4; --line:#e3e3e0; --text:#191919; --muted:#666666;
          --bar:#257de0; --good:#0aac23; --warning:#fbb315; --serious:#f18a59; --critical:#dc3c3d; --neutral:#9c9c9c; }}
  @media (prefers-color-scheme: dark) {{
    :root {{ --surface:#191919; --panel:#232323; --line:#383838; --text:#efefef; --muted:#9c9c9c; --bar:#338ced; }} }}
  * {{ box-sizing:border-box; }}
  body {{ margin:0; font:14px/1.5 system-ui,-apple-system,"Segoe UI",sans-serif; background:var(--surface); color:var(--text); }}
  main {{ max-width:1180px; margin:0 auto; padding:28px 24px 60px; }}
  h1 {{ font-size:24px; margin:0 0 4px; }} h2 {{ font-size:17px; margin:36px 0 12px; }}
  .muted {{ color:var(--muted); margin:0; }}
  .verdict {{ margin:20px 0 8px; padding:18px 20px; border-radius:10px; border-left:8px solid var(--{verdict_css});
             background:var(--panel); display:flex; gap:18px; align-items:center; }}
  .verdict b {{ font-size:28px; letter-spacing:.5px; }}
  .tiles {{ display:grid; grid-template-columns:repeat(auto-fit,minmax(150px,1fr)); gap:12px; }}
  .tile {{ background:var(--panel); border-radius:10px; padding:14px 16px; }}
  .tile-label {{ color:var(--muted); font-size:13px; }} .tile-value {{ font-size:28px; font-weight:650; }}
  .tile-note {{ color:var(--muted); font-size:12px; min-height:18px; }}
  .grid2 {{ display:grid; grid-template-columns:1fr 1fr; gap:24px; }}
  @media (max-width:800px) {{ .grid2 {{ grid-template-columns:1fr; }} }}
  .card {{ background:var(--panel); border-radius:10px; padding:16px 18px; }}
  .card h3 {{ margin:0 0 10px; font-size:14px; }}
  .bar-row {{ display:grid; grid-template-columns:90px 1fr 34px; gap:10px; align-items:center; padding:4px 0; }}
  .bar-row:hover .bar {{ filter:brightness(1.15); }}
  .bar-track {{ height:14px; }} .bar {{ display:block; height:100%; background:var(--bar); border-radius:0 4px 4px 0; min-width:2px; }}
  .bar-value {{ text-align:right; font-variant-numeric:tabular-nums; }}
  table {{ width:100%; border-collapse:collapse; }}
  th, td {{ text-align:left; padding:7px 10px; border-bottom:1px solid var(--line); vertical-align:top; }}
  th {{ color:var(--muted); font-weight:600; font-size:12px; text-transform:uppercase; letter-spacing:.4px; }}
  td.num {{ text-align:right; font-variant-numeric:tabular-nums; }}
  tr:hover td {{ background:var(--panel); }}
  .pill {{ display:inline-block; white-space:nowrap; padding:1px 9px; border-radius:999px; font-size:12px; font-weight:600;
          border:1.5px solid var(--neutral); }}
  .pill.good {{ border-color:var(--good); }} .pill.warning {{ border-color:var(--warning); }}
  .pill.serious {{ border-color:var(--serious); }} .pill.critical {{ border-color:var(--critical); }}
  .pill span {{ font-weight:800; }}
  .pill.good span {{ color:var(--good); }} .pill.critical span {{ color:var(--critical); }}
  .pill.warning span {{ color:#b07a00; }} .pill.serious span {{ color:#c85a25; }}
  details summary {{ cursor:pointer; color:var(--muted); margin:10px 0; }}
  code {{ font-size:12px; }}
</style></head>
<body><main>
  <h1>OffenderWatch — QA testing phase</h1>
  <p class="muted">Environment: {esc(env_label)} · Dashboard generated {datetime.now().strftime('%d/%m/%Y %H:%M')} from real test data</p>

  <div class="verdict"><b>{verdict}</b><span>{esc(verdict_text)}</span></div>

  <h2>1 · Test execution</h2>
  <div class="tiles">
    {tile("Test cases", total)}
    {tile("Executed", executed, f"{executed / total:.0%} of suite" if total else "")}
    {tile("Passed", status_counts["Passed"], f"pass rate {pass_rate}")}
    {tile("Failed", status_counts["Failed"], "each linked to a bug")}
    {tile("Blocked / not run", status_counts["Blocked"] + status_counts["Not run"])}
  </div>

  <h2>2 · Requirement coverage</h2>
  <p class="muted" style="margin-bottom:10px">{len(REQUIREMENTS) - req_states["Not covered"]} of {len(REQUIREMENTS)} requirements covered ·
     {req_states["Pass"]} passing · {req_states["Fail"]} failing</p>
  <table><thead><tr><th>Req</th><th>What it requires</th><th class="num">Tests</th><th class="num">Pass</th>
    <th class="num">Fail</th><th>State</th><th>Open bugs</th></tr></thead><tbody>{coverage_rows}</tbody></table>

  <h2>3 · Defects</h2>
  <div class="grid2">
    <div class="card"><h3>By severity ({len(bugs)} total)</h3>{bar_rows(sev_counts, SEVERITIES, len(bugs))}</div>
    <div class="card"><h3>By status</h3>{bar_rows(bug_status_counts, BUG_STATUSES, len(bugs))}</div>
  </div>
  <details><summary>Show all {len(bugs)} defects</summary>
    <table><thead><tr><th>ID</th><th>Title</th><th>Severity</th><th>Requirement</th><th>Layer</th><th>Status</th></tr></thead>
    <tbody>{bug_rows}</tbody></table></details>

  <h2>4 · Automation</h2>
  <div class="tiles">
    {tile("Automated test cases", automated_count, f"of {total} ({automated_count / total:.0%})" if total else "")}
    {tile("Manual only", total - automated_count)}
    {tile("Passed", run_counts["passed"], "latest run")}
    {tile("Known bugs (xfail)", run_counts["xfail"], "fail as expected")}
    {tile("Unexpected", unexpected, "failed or XPASS – investigate")}
  </div>
  {run_block}
  <details><summary>Show every automated check</summary>
    <table><thead><tr><th>Test</th><th>Test case</th><th>Result</th><th>Note</th></tr></thead>
    <tbody>{result_rows}</tbody></table></details>
</main></body></html>"""


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Generate the QA dashboard from real results.")
    parser.add_argument("--env", default="not specified", help="label of the tested environment")
    args = parser.parse_args()
    OUTPUT.parent.mkdir(exist_ok=True)
    OUTPUT.write_text(build(args.env), encoding="utf-8")
    print(f"Dashboard written to {OUTPUT}")
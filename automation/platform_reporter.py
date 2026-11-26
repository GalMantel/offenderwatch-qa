"""pytest plugin: reports a run into the Test Management Platform while it executes (Part 5).

Integration model: PUSH. The suite reports into the platform as it runs: the collected
scenarios, each scenario starting, each result, its evidence, and the end of the run.
pytest's own hooks give each state change the moment it happens, so nothing is parsed from
console output, and pytest's xfail/BUG-xx knowledge is kept exactly.

Switched on only when PLATFORM_URL is set. Without it, `pytest` behaves exactly as before.

  PLATFORM_URL             platform API, e.g. http://localhost:5080
  PLATFORM_RUN_ID          run created by the platform (it launched this pytest process)
  PLATFORM_ENVIRONMENT_ID  standalone use only: no run id given, so the plugin creates a run on
                           this environment (or on the default one)

Evidence per scenario (TM-08):
  log           this scenario's phases, captured output/logging, HTTP calls, and the failure
  screenshot    UI scenarios: the page at the end of the test; at the failure if it failed
  http-exchange API calls the scenario made; "final" is the last call of the test body (for a
                failure: the request/response just before the failing assertion), so the
                clean-up DELETE in teardown is never mistaken for the call under test

Test data (TM-06): every offender / location point the API answers with 201 is registered with
the platform at once, attributed to this run and the scenario that created it.

The plugin never fails a test: if the platform cannot be reached it warns and the suite goes on.
"""
import json
import os
import re
import warnings
from datetime import datetime, timezone

import pytest
import requests

from api import client as offender_client

REQUIREMENT = re.compile(r"(?:FR|API)-\d{2}")
BUG = re.compile(r"BUG-\d+")
OFFENDER_CREATED = re.compile(r"/api/offenders/?$")
LOCATION_CREATED = re.compile(r"/api/offenders/(\d+)/locations/?$")
MAX_BODY_CHARS = 20_000
FAILURE_OUTCOMES = {"Failed", "Error", "ExpectedFail"}


def pytest_configure(config):
    url = os.environ.get("PLATFORM_URL")
    if url and not hasattr(config, "workerinput"):
        config.pluginmanager.register(PlatformReporter(config, url), "platform-reporter")


class PlatformError(Exception):
    pass


class PlatformClient:
    """Thin JSON client for the platform API. Separate session: its own calls are never observed."""

    def __init__(self, url):
        self.base = url.rstrip("/")
        self.session = requests.Session()

    def call(self, method, path, **kwargs):
        try:
            response = self.session.request(method, f"{self.base}{path}", timeout=15, **kwargs)
        except requests.RequestException as error:
            raise PlatformError(f"{method} {path}: platform unreachable ({error})") from error
        if response.status_code >= 400:
            raise PlatformError(f"{method} {path}: {response.status_code} {response.text[:300]}")
        return response.json() if response.content else None


class Scenario:
    """Everything captured for one test while it runs."""

    def __init__(self, nodeid):
        self.nodeid = nodeid
        self.reports = {}
        self.log = [f"=== {nodeid}", f"started {now_iso()}"]
        self.exchanges = []
        self.failure_message = None
        self.screenshot = None


class PlatformReporter:
    def __init__(self, config, url):
        self.config = config
        self.platform = PlatformClient(url)
        self.run_id = os.environ.get("PLATFORM_RUN_ID")
        self.enabled = True
        self.phase = None
        self.current = None
        self.scenarios = {}
        self.warned = set()

    # ---- run lifecycle ---------------------------------------------------------------

    def pytest_sessionstart(self, session):
        base_url = (self.config.getoption("base_url", None) or "").rstrip("/")
        try:
            if self.run_id:
                run = self.platform.call("GET", f"/api/runs/{self.run_id}")["run"]
            else:
                env_id = os.environ.get("PLATFORM_ENVIRONMENT_ID")
                body = {"trigger": "Api", "runner": "pytest"}
                if env_id:
                    body["environmentId"] = int(env_id)
                run = self.platform.call("POST", "/api/runs", json=body)
                self.run_id = run["id"]
        except PlatformError as error:
            self.disable(f"cannot open the run, results are NOT reported: {error}")
            return

        # The run must test the URL it says it tests (TM-01).
        if base_url != run["baseUrl"].rstrip("/"):
            self.send("POST", f"/api/runs/{self.run_id}/finish", json={"status": "Aborted"})
            self.enabled = False
            pytest.exit(f"Platform run {self.run_id} targets {run['baseUrl']} ({run['environmentName']}), "
                        f"but pytest --base-url is '{base_url}'. Pass the environment's URL.", returncode=4)
        self.send("POST", f"/api/runs/{self.run_id}/start",
                  json={"runner": "pytest", "codeVersion": code_version(str(self.config.rootpath))})
        offender_client.response_observers.append(self.observe_response)

    def pytest_collection_finish(self, session):
        if not self.enabled or not session.items:
            return
        self.send("POST", f"/api/runs/{self.run_id}/scenarios",
                  json={"scenarios": [describe(item) for item in session.items]})

    def pytest_sessionfinish(self, session, exitstatus):
        if self.observe_response in offender_client.response_observers:
            offender_client.response_observers.remove(self.observe_response)
        if not self.enabled:
            return
        status = "Stopped" if exitstatus == pytest.ExitCode.INTERRUPTED else "Completed"
        try:
            self.platform.call("POST", f"/api/runs/{self.run_id}/finish", json={"status": status})
        except PlatformError as error:
            # 409: the platform already ended the run (e.g. it was stopped from the UI).
            if " 409 " not in str(error):
                self.warn(f"could not finish run: {error}")

    def pytest_terminal_summary(self, terminalreporter):
        if self.enabled and self.run_id:
            terminalreporter.write_line(f"Results reported to the platform: run {self.run_id} ({self.platform.base})")

    # ---- one scenario ------------------------------------------------------------------

    def pytest_runtest_logstart(self, nodeid, location):
        if not self.enabled:
            return
        self.current = self.scenarios[nodeid] = Scenario(nodeid)
        self.send("POST", f"/api/runs/{self.run_id}/scenarios/started", json={"externalId": nodeid})

    @pytest.hookimpl(wrapper=True, tryfirst=True)
    def pytest_runtest_setup(self, item):
        return (yield from self.in_phase("setup"))

    @pytest.hookimpl(wrapper=True, tryfirst=True)
    def pytest_runtest_call(self, item):
        return (yield from self.in_phase("call"))

    @pytest.hookimpl(wrapper=True, tryfirst=True)
    def pytest_runtest_teardown(self, item):
        return (yield from self.in_phase("teardown"))

    def in_phase(self, phase):
        self.phase = phase
        if self.current:
            self.current.log.append(f"--- {phase} ---")
        return (yield)

    @pytest.hookimpl(wrapper=True, tryfirst=True)
    def pytest_runtest_makereport(self, item, call):
        # tryfirst on a wrapper = outermost: the report already carries xfail's changes here.
        report = yield
        scenario = self.scenarios.get(item.nodeid)
        if not self.enabled or scenario is None:
            return report

        scenario.reports[report.when] = report
        # pytest files an xfail as "skipped" and a non-strict xpass as "passed"; say what it means.
        if hasattr(report, "wasxfail"):
            outcome = f"xfailed (known bug: {report.wasxfail})" if report.skipped else f"XPASS (known bug: {report.wasxfail})"
        else:
            outcome = report.outcome
        scenario.log.append(f"{report.when}: {outcome} in {report.duration:.3f} s")
        for title, content in report.sections:
            if title.endswith(f" {report.when}"):
                scenario.log.append(f"[{title}]\n{content.rstrip()}")

        if call.excinfo is not None and scenario.failure_message is None and report.when != "teardown":
            scenario.failure_message = call.excinfo.exconly()[:5000]
            scenario.log.append(f"[failure]\n{report.longreprtext}")

        # Screenshot while the page is still open: at the failure, or the final state of the test.
        page = item.funcargs.get("page") if hasattr(item, "funcargs") else None
        if page is not None and report.when in ("setup", "call") and (call.excinfo or report.when == "call"):
            if scenario.screenshot is None:
                try:
                    scenario.screenshot = page.screenshot(full_page=True)
                except Exception as error:  # e.g. the browser crashed
                    scenario.log.append(f"[screenshot failed] {error}")
        return report

    def pytest_runtest_logfinish(self, nodeid, location):
        scenario = self.scenarios.pop(nodeid, None)
        self.current = None
        self.phase = None
        if not self.enabled or scenario is None:
            return

        outcome, report = classify(scenario.reports)
        item_bug = bug_of(scenario.reports)
        duration_ms = sum(r.duration for r in scenario.reports.values()) * 1000
        body = {"externalId": nodeid, "outcome": outcome, "durationMs": round(duration_ms, 1), "bugRef": item_bug}
        if outcome != "Passed" and report is not None:
            body["failureMessage"] = failure_message(outcome, report, scenario)
            if report.longrepr is not None and outcome != "Skipped":
                body["stackTrace"] = report.longreprtext[:200_000]
        scenario.log.append(f"finished {now_iso()}: {outcome}" + (f" ({item_bug})" if item_bug else ""))

        result = self.send("POST", f"/api/runs/{self.run_id}/scenarios/finished", json=body)
        if result is None:
            return
        self.upload(result["id"], "Log", "log.txt", "\n".join(scenario.log).encode(), "text/plain")
        if scenario.screenshot:
            kind = "FailureScreenshot" if outcome in FAILURE_OUTCOMES else "Screenshot"
            self.upload(result["id"], kind, "screenshot.png", scenario.screenshot, "image/png")
        if scenario.exchanges:
            exchanges = json.dumps(http_evidence(scenario.exchanges), indent=2).encode()
            self.upload(result["id"], "HttpExchange", "http.json", exchanges, "application/json")

    # ---- HTTP calls of the application client --------------------------------------------

    def observe_response(self, response):
        scenario = self.current
        request = response.request
        exchange = {
            "phase": self.phase or "outside a test",
            "at": now_iso(),
            "elapsedMs": round(response.elapsed.total_seconds() * 1000, 1),
            "request": {"method": request.method, "url": request.url, "body": text_of(request.body)},
            "response": {"status": response.status_code,
                         "contentType": response.headers.get("Content-Type"),
                         "body": text_of(response.content)},
        }
        if scenario is not None:
            scenario.exchanges.append(exchange)
            scenario.log.append(f"[http] {request.method} {request.url} -> {response.status_code}"
                                f" ({exchange['elapsedMs']} ms)")
        self.register_created_data(request, response, scenario)

    def register_created_data(self, request, response, scenario):
        """TM-06: anything the API says it created (201) belongs to this run, even if a bug created it."""
        if request.method != "POST" or response.status_code != 201:
            return
        path = requests.utils.urlparse(request.url).path
        try:
            created_id = response.json().get("id")
        except ValueError:
            created_id = None
        record = None
        if OFFENDER_CREATED.search(path) and created_id is not None:
            record = {"kind": "Offender", "externalId": str(created_id)}
        elif match := LOCATION_CREATED.search(path):
            # The API answers {"ok": true} without an id. The point's own timestamp (from the request)
            # identifies it in the offender's trail, so the clean-up can check whether it still exists.
            record = {"kind": "Location", "parentExternalId": match.group(1),
                      "externalId": str(created_id) if created_id is not None
                      else f"{match.group(1)}@{point_timestamp(request) or now_iso()}"}
        if record is None:
            return
        if scenario is not None:
            record["scenarioExternalId"] = scenario.nodeid
        self.send("POST", f"/api/runs/{self.run_id}/test-data", json=record)

    # ---- helpers -------------------------------------------------------------------------

    def upload(self, result_id, kind, name, content, content_type):
        self.send("POST", f"/api/results/{result_id}/evidence", data={"kind": kind},
                  files={"file": (name, content, content_type)})

    def send(self, method, path, **kwargs):
        if not self.enabled:
            return None
        try:
            return self.platform.call(method, path, **kwargs)
        except PlatformError as error:
            self.warn(str(error))
            return None

    def disable(self, message):
        self.enabled = False
        self.warn(message)

    def warn(self, message):
        if message not in self.warned:
            self.warned.add(message)
            warnings.warn(f"[platform] {message}", stacklevel=2)


def describe(item):
    """Scenario description from the test itself: markers give the layer, the docstring gives
    the test-case and requirement ids ("TC-19 | FR-03, API-03")."""
    doc = (getattr(getattr(item, "function", None), "__doc__", None) or "").strip().splitlines()
    first = doc[0] if doc else ""
    refs, _, reqs = first.partition("|")
    layer = "Ui" if item.get_closest_marker("ui") else "Api" if item.get_closest_marker("api") else "Unknown"
    return {
        "externalId": item.nodeid,
        "name": item.name,
        "layer": layer,
        "testCaseRefs": refs.strip()[:200] if refs.strip().startswith("TC-") else None,
        "requirements": ", ".join(dict.fromkeys(REQUIREMENT.findall(reqs or first))) or None,
    }


def classify(reports):
    """Final outcome from the setup / call / teardown reports. xfail keeps its meaning (§5.2)."""
    for when in ("setup", "call"):
        report = reports.get(when)
        if report is None:
            continue
        if hasattr(report, "wasxfail"):
            return ("ExpectedFail" if report.skipped else "UnexpectedPass"), report
        if report.failed:
            if "[XPASS(strict)]" in report.longreprtext:
                return "UnexpectedPass", report
            return ("Failed" if when == "call" else "Error"), report
        if report.skipped:
            return "Skipped", report
    teardown = reports.get("teardown")
    if teardown is not None and teardown.failed:
        return "Error", teardown
    return "Passed", reports.get("call")


def bug_of(reports):
    for report in reports.values():
        text = getattr(report, "wasxfail", "") or (report.longreprtext if report.failed else "")
        if match := BUG.search(text or ""):
            return match.group(0)
    return None


def failure_message(outcome, report, scenario):
    if outcome == "UnexpectedPass":
        return "Passed although marked as a known bug: " + (getattr(report, "wasxfail", "") or report.longreprtext)
    if outcome == "Skipped":
        longrepr = report.longrepr
        return str(longrepr[2] if isinstance(longrepr, tuple) else longrepr)[:5000]
    return scenario.failure_message or report.longreprtext[:5000]


def http_evidence(exchanges):
    in_body = [e for e in exchanges if e["phase"] == "call"] or [e for e in exchanges if e["phase"] == "setup"]
    return {"final": in_body[-1] if in_body else exchanges[-1], "exchanges": exchanges}


def code_version(folder):
    """Version of the test code: the git commit, plus a fingerprint of uncommitted changes, e.g.
    'a1b2c3d' or 'a1b2c3d+dirty.5e6f7a8b'. Two runs with the same value ran the same test code, so
    the platform can tell flakiness (same code, different outcome) from a code change (B-01).
    None outside a git checkout: the platform then does not judge flakiness for the run."""
    import hashlib
    import subprocess

    def git(*args):
        return subprocess.run(["git", "-C", folder, *args], capture_output=True, timeout=10, check=True).stdout

    try:
        commit = git("rev-parse", "--short=7", "HEAD").decode().strip()
        diff = git("diff", "HEAD", "--", ".")
    except (OSError, subprocess.SubprocessError):
        return None
    return f"{commit}+dirty.{hashlib.sha256(diff).hexdigest()[:8]}" if diff else commit


def point_timestamp(request):
    try:
        return json.loads(request.body).get("timestamp")
    except (TypeError, ValueError, AttributeError):
        return None


def text_of(body):
    if body is None:
        return None
    if isinstance(body, bytes):
        body = body.decode("utf-8", errors="replace")
    return body if len(body) <= MAX_BODY_CHARS else body[:MAX_BODY_CHARS] + f"... [{len(body)} chars]"


def now_iso():
    return datetime.now(timezone.utc).isoformat(timespec="milliseconds")

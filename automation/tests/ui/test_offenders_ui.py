import math
import random
import string

import pytest
from playwright.sync_api import expect

from api.client import valid_location, valid_offender
from checks import require
from pages.offenders_page import OffendersPage

pytestmark = pytest.mark.ui


def unique_last_name():
    return "Ui" + "".join(random.choices(string.ascii_lowercase, k=6))


@pytest.fixture
def ui(page, base_url):
    offenders = OffendersPage(page, base_url)
    offenders.open()
    return offenders


@pytest.fixture
def ui_offender(api, cleanup):
    """Offender created through the API with a unique last name, so the UI can find it by search."""
    offender = api.create_offender(valid_offender(lastName=unique_last_name(), riskLevel="High")).json()
    cleanup.append(offender["id"])
    return offender


# ---------- Should PASS ----------

def test_search_exact_case_finds_offender(ui):
    """TC-03 | FR-02"""
    ui.search("Amar")
    expect(ui.offender_cell("Amar", "Noa")).to_be_visible()


def test_latest_reading_shows_valid_point(ui, api, ui_offender):
    """TC-44 control | FR-09  (positive control for the BUG-15 test: same steps, valid signal)"""
    api.add_location(ui_offender["id"], valid_location(signal=3, batteryPct=77))
    ui.search(ui_offender["lastName"])
    ui.select_offender(ui_offender["lastName"], ui_offender["firstName"])
    expect(ui.trail_row(77)).to_be_visible(timeout=5000)  # same locator the BUG-15 test relies on
    expect(ui.battery_reading(77)).to_be_visible()


# ---------- Known bugs (xfail) ----------

@pytest.mark.xfail(reason="BUG-01: pager shows fewer pages than ceil(total/5)", raises=AssertionError)
def test_pager_reaches_every_page(ui, api, cleanup):
    """TC-01 | FR-01"""
    # BUG-01 only shows when total is NOT a multiple of 5 (floor == ceil otherwise),
    # so add offenders until there is a partial last page.
    total = api.list_offenders().json()["total"]
    while total % 5 == 0:
        created = api.create_offender(valid_offender(lastName=unique_last_name())).json()
        cleanup.append(created["id"])
        total += 1
    ui.open()  # reload so the UI sees the new total
    assert ui.count_pages() == math.ceil(total / 5)


@pytest.mark.xfail(reason="BUG-02: search is case-sensitive", raises=AssertionError)
def test_search_lowercase_finds_offender(ui, ui_offender):
    """TC-04 | FR-02"""
    # The "Ui..." offender sorts late, so it is NOT on page 1: it can only be
    # visible if the lowercase search really matched it.
    ui.search(ui_offender["lastName"].lower())
    expect(ui.offender_cell(ui_offender["lastName"], ui_offender["firstName"])).to_be_visible(timeout=3000)


@pytest.mark.xfail(reason="BUG-03: UI displays dates of birth one month earlier", raises=AssertionError)
def test_date_of_birth_displayed_as_stored(ui, ui_offender):
    """TC-10 | FR-06  (stored DOB is 1990-03-15)"""
    ui.search(ui_offender["lastName"])
    row = ui.offender_row(ui_offender["lastName"], ui_offender["firstName"])
    expect(row).to_contain_text("15/03/1990", timeout=3000)


@pytest.mark.xfail(reason="BUG-12: Latest reading shows the oldest point", raises=AssertionError)
def test_latest_reading_shows_newest_point(ui, api):
    """TC-34 | FR-09"""
    trail = api.get_trail(1).json()
    newest = max(trail, key=lambda p: p["timestamp"])
    ui.search("Cohen")  # don't rely on David Cohen being on page 1: test data shifts the pager
    ui.select_offender("Cohen", "David")
    expect(ui.battery_reading(newest["batteryPct"])).to_be_visible(timeout=3000)


@pytest.mark.xfail(reason="BUG-09: editing an offender resets risk level to Low", raises=AssertionError)
def test_edit_keeps_unchanged_risk_level(ui, api, ui_offender):
    """TC-28 | FR-04"""
    ui.search(ui_offender["lastName"])
    ui.edit_offender(ui_offender["lastName"], ui_offender["firstName"], first_name="Edited")
    saved = api.get_offender(ui_offender["id"]).json()
    assert saved["firstName"] == "Edited"
    assert saved["riskLevel"] == "High"


@pytest.mark.xfail(reason="BUG-15: page crashes when a point has signal > 5", raises=AssertionError)
def test_offender_page_survives_bad_signal(ui, api, ui_offender):
    """TC-44 | FR-07, FR-09"""
    added = api.add_location(ui_offender["id"], valid_location(signal=6, batteryPct=77))
    require(added.status_code == 201, f"add location returned {added.status_code}")
    errors = []
    ui.page.on("pageerror", lambda e: errors.append(str(e)))  # catch the JS crash itself
    ui.search(ui_offender["lastName"])
    ui.select_offender(ui_offender["lastName"], ui_offender["firstName"])
    # The "Latest reading" panel can flash with the point's battery ~0.4 s BEFORE the crash, so
    # it proves nothing (checking it made this test pass by timing). The crash happens while the
    # trail table renders the point: its row appears only if the page survived the bad signal.
    expect(ui.trail_row(77)).to_be_visible(timeout=5000)
    expect(ui.battery_reading(77)).to_be_visible()
    assert errors == [], f"JavaScript errors on page: {errors}"

def test_edit_without_changes_keeps_date_of_birth(ui, api, ui_offender):
    """TC-48 | FR-04, FR-06  (the list shows the date wrongly, BUG-03; the form must not save it wrongly)"""
    ui.search(ui_offender["lastName"])
    ui.edit_offender(ui_offender["lastName"], ui_offender["firstName"])  # open Edit, change nothing, Save
    saved = api.get_offender(ui_offender["id"]).json()
    assert saved["dateOfBirth"] == ui_offender["dateOfBirth"]

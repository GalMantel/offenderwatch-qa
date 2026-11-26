import math
from datetime import date, timedelta

import pytest

from api.client import valid_location, valid_offender
from checks import require

pytestmark = pytest.mark.api

DAVID_COHEN_ID = 1  # seeded offender with 16 trail points


def remember(response, cleanup):
    """If the API created an offender, register it so it gets deleted after the test."""
    if response.status_code in (200, 201) and response.text:
        cleanup.append(response.json()["id"])


# ---------- Tests that should PASS ----------

def test_create_valid_offender_returns_201(api, cleanup):
    """TC-18 | API-02, FR-03"""
    payload = valid_offender()
    response = api.create_offender(payload)
    remember(response, cleanup)
    assert response.status_code == 201
    body = response.json()
    for field in ("firstName", "lastName", "nationalId", "dateOfBirth", "riskLevel", "status"):
        assert body[field] == payload[field]


def test_delete_offender_returns_204(api, new_offender):
    """TC-25 | API-02, FR-05"""
    response = api.delete_offender(new_offender["id"])
    assert response.status_code == 204


def all_offenders(api, page_size=100):
    """Every offender, read page by page. Stops on an empty page instead of trusting
    totalPages, which is wrong because of BUG-01."""
    offenders, page = [], 1
    while True:
        items = api.list_offenders(page=page, page_size=page_size).json()["items"]
        if not items:
            return offenders
        offenders += items
        page += 1


def test_stats_offender_counts_match_real_data(api):
    """TC-45 | FR-11, API-05"""
    offenders = all_offenders(api)
    stats = api.get_stats().json()
    assert stats["totalOffenders"] == len(offenders)
    assert stats["activeOffenders"] == sum(o["status"] == "Active" for o in offenders)


def test_stats_offender_count_updates_after_create(api, cleanup):
    """TC-47 | FR-11, API-05"""
    before = api.get_stats().json()["totalOffenders"]
    response = api.create_offender(valid_offender())
    remember(response, cleanup)
    require(response.status_code == 201, f"create returned {response.status_code}")
    after = api.get_stats().json()["totalOffenders"]
    assert after == before + 1


# ---------- Tests that FAIL because of known bugs (xfail) ----------

@pytest.mark.xfail(reason="BUG-01: totalPages is rounded down instead of up", raises=AssertionError)
def test_total_pages_is_ceiling_of_total(api):
    """TC-01 | FR-01, API-01"""
    total = api.list_offenders().json()["total"]
    page_size = total - 1  # guarantees total is NOT a multiple of page size
    body = api.list_offenders(page_size=page_size).json()
    assert body["totalPages"] == math.ceil(total / page_size)


@pytest.mark.xfail(reason="BUG-02: search is case-sensitive", raises=AssertionError)
def test_search_is_case_insensitive(api):
    """TC-04 | FR-02, API-01"""
    body = api.list_offenders(search="amar").json()
    assert any(o["lastName"] == "Amar" for o in body["items"])


@pytest.mark.xfail(reason="BUG-04: required last name not enforced", raises=AssertionError)
def test_missing_last_name_returns_400(api, cleanup):
    """TC-19 | FR-03, API-03"""
    response = api.create_offender(valid_offender(lastName=""))
    remember(response, cleanup)
    assert response.status_code == 400


@pytest.mark.xfail(reason="BUG-04: required national ID not enforced", raises=AssertionError)
def test_missing_national_id_returns_400(api, cleanup):
    """TC-19 | FR-03, API-03"""
    response = api.create_offender(valid_offender(nationalId=""))
    remember(response, cleanup)
    assert response.status_code == 400


@pytest.mark.xfail(reason="BUG-05: duplicate national ID accepted", raises=AssertionError)
def test_duplicate_national_id_returns_400(api, new_offender, cleanup):
    """TC-20 | FR-03, API-03"""
    response = api.create_offender(valid_offender(nationalId=new_offender["nationalId"]))
    remember(response, cleanup)
    assert response.status_code == 400


@pytest.mark.xfail(reason="BUG-06: future date of birth accepted", raises=AssertionError)
def test_future_date_of_birth_returns_400(api, cleanup):
    """TC-21 | FR-03, API-03"""
    next_year = (date.today() + timedelta(days=365)).isoformat()  # always in the future, whenever the test runs
    response = api.create_offender(valid_offender(dateOfBirth=next_year))
    remember(response, cleanup)
    assert response.status_code == 400


@pytest.mark.xfail(reason="BUG-07: invalid riskLevel/status values accepted", raises=AssertionError)
@pytest.mark.parametrize("field, value", [
    ("riskLevel", "Extreme"),   # allowed: Low / Medium / High
    ("status", "Sleeping"),     # allowed: Active / Inactive
])
def test_invalid_enum_value_returns_400(api, cleanup, field, value):
    """TC-22 | FR-03, API-03"""
    response = api.create_offender(valid_offender(**{field: value}))
    remember(response, cleanup)
    assert response.status_code == 400


@pytest.mark.xfail(reason="BUG-08: unknown offender returns 200 instead of 404", raises=AssertionError)
def test_unknown_offender_returns_404(api):
    """TC-23 | API-02"""
    assert api.get_offender(999999).status_code == 404


@pytest.mark.xfail(reason="BUG-11: trail is ordered by id, not by timestamp", raises=AssertionError)
def test_trail_is_chronological(api):
    """TC-32 | API-04, FR-07"""
    trail = api.get_trail(DAVID_COHEN_ID).json()
    timestamps = [point["timestamp"] for point in trail]
    assert timestamps == sorted(timestamps)


@pytest.mark.xfail(reason="BUG-10: deleting an offender leaves its trail points", raises=AssertionError)
def test_delete_offender_removes_trail(api, new_offender):
    """TC-30 | FR-05, API-05"""
    added = api.add_location(new_offender["id"], valid_location())
    require(added.status_code == 201, f"add location returned {added.status_code}")
    points_before = api.get_stats().json()["totalLocationPoints"]
    deleted = api.delete_offender(new_offender["id"])
    require(deleted.status_code == 204, f"delete returned {deleted.status_code}")

    # FR-11 / API-05: the deleted offender's point must leave the stored total.
    assert api.get_stats().json()["totalLocationPoints"] == points_before - 1
    # FR-05: no trail data left. A 200 [] is accepted here on purpose: answering 200
    # instead of 404 for an unknown offender is BUG-08, covered by its own test.
    response = api.get_trail(new_offender["id"])
    assert response.status_code == 404 or response.json() == []


@pytest.mark.xfail(reason="BUG-13: location values are not validated", raises=AssertionError)
@pytest.mark.parametrize("field, value", [
    # TC-38: coordinates just outside the valid range (|lat| <= 90, |lon| <= 180)
    ("lat", 91),
    ("lat", 90.0001),
    ("lat", -91),
    ("lon", 180.5),
    ("lon", -181),
    # TC-39: speed >= 0
    ("speedKmh", -1),
    # TC-40: battery 0..100
    ("batteryPct", -1),
    ("batteryPct", 101),
    # TC-41: signal 1..5
    ("signal", 0),
    ("signal", 6),
])
def test_invalid_location_returns_400(api, new_offender, field, value):
    """TC-38..TC-41 | FR-10, API-03"""
    response = api.add_location(new_offender["id"], valid_location(**{field: value}))
    assert response.status_code == 400

# ---------- Not-found handling and paging edge cases ----------

@pytest.mark.xfail(reason="BUG-08: trail of unknown offender returns 200 [] instead of 404", raises=AssertionError)
def test_unknown_offender_trail_returns_404(api):
    """TC-24 | API-02"""
    assert api.get_trail(999999).status_code == 404


def test_add_location_to_unknown_offender_returns_404(api):
    """TC-42 | API-02, FR-10"""
    assert api.add_location(999999, valid_location()).status_code == 404


def test_update_unknown_offender_returns_404(api):
    """TC-50 | API-02"""
    assert api.update_offender(999999, valid_offender()).status_code == 404


def test_delete_unknown_offender_returns_404(api):
    """TC-51 | API-02, FR-05"""
    assert api.delete_offender(999999).status_code == 404


# Not named "page": that is Playwright's browser fixture, and the plugin would tag this API test with a browser.
@pytest.mark.parametrize("page_number, page_size", [(0, 5), (-1, 5), (1, 0), (1, -5)])
def test_out_of_range_paging_params_give_consistent_metadata(api, page_number, page_size):
    """TC-52 | API-01"""
    response = api.list_offenders(page=page_number, page_size=page_size)
    assert response.status_code in (200, 400)  # rejecting is fine; crashing is not
    if response.status_code == 200:
        body = response.json()
        # The metadata must describe the page actually returned.
        assert body["page"] >= 1 and body["pageSize"] >= 1
        assert len(body["items"]) <= body["pageSize"]
        assert body["items"] == api.list_offenders(page=body["page"], page_size=body["pageSize"]).json()["items"]


def test_page_past_the_end_is_empty_with_correct_totals(api):
    """TC-52 | API-01"""
    total = api.list_offenders().json()["total"]
    body = api.list_offenders(page=999, page_size=5).json()
    assert body["items"] == []
    assert body["total"] == total


# ---------- PUT validation (API-03: POST/PUT enforce the same rules) ----------

@pytest.mark.xfail(reason="BUG-16: PUT /api/offenders/{id} does not validate its payload", raises=AssertionError)
@pytest.mark.parametrize("field, value", [
    ("firstName", ""),
    ("lastName", ""),
    ("nationalId", ""),
    ("nationalId", "DUPLICATE"),   # replaced by another offender's national ID
    ("dateOfBirth", "FUTURE"),     # replaced by a date one year from today
    ("riskLevel", "Extreme"),
    ("status", "Sleeping"),
])
def test_update_with_invalid_value_returns_400(api, new_offender, cleanup, field, value):
    """TC-49 | API-03, FR-03, FR-04"""
    if value == "DUPLICATE":
        other = api.create_offender(valid_offender())
        require(other.status_code == 201, f"create returned {other.status_code}")
        cleanup.append(other.json()["id"])
        value = other.json()["nationalId"]
    elif value == "FUTURE":
        value = (date.today() + timedelta(days=365)).isoformat()
    payload = {k: new_offender[k] for k in
               ("firstName", "lastName", "nationalId", "dateOfBirth", "riskLevel", "status")}
    response = api.update_offender(new_offender["id"], {**payload, field: value})
    assert response.status_code == 400
    # Nothing may be saved when the request is rejected.
    assert api.get_offender(new_offender["id"]).json()[field] == new_offender[field]

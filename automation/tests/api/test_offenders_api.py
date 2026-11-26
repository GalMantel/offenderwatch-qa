import math
from datetime import date, timedelta

import pytest

from api.client import valid_location, valid_offender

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


def test_stats_offender_count_updates_after_create(api, cleanup):
    """TC-45 | FR-11, API-05"""
    before = api.get_stats().json()["totalOffenders"]
    remember(api.create_offender(valid_offender()), cleanup)
    after = api.get_stats().json()["totalOffenders"]
    assert after == before + 1


# ---------- Tests that FAIL because of known bugs (xfail) ----------

@pytest.mark.xfail(reason="BUG-01: totalPages is rounded down instead of up")
def test_total_pages_is_ceiling_of_total(api):
    """TC-01 | FR-01, API-01"""
    total = api.list_offenders().json()["total"]
    page_size = total - 1  # guarantees total is NOT a multiple of page size
    body = api.list_offenders(page_size=page_size).json()
    assert body["totalPages"] == math.ceil(total / page_size)


@pytest.mark.xfail(reason="BUG-02: search is case-sensitive")
def test_search_is_case_insensitive(api):
    """TC-04 | FR-02, API-01"""
    body = api.list_offenders(search="amar").json()
    assert any(o["lastName"] == "Amar" for o in body["items"])


@pytest.mark.xfail(reason="BUG-04: required last name not enforced")
def test_missing_last_name_returns_400(api, cleanup):
    """TC-19 | FR-03, API-03"""
    response = api.create_offender(valid_offender(lastName=""))
    remember(response, cleanup)
    assert response.status_code == 400


@pytest.mark.xfail(reason="BUG-05: duplicate national ID accepted")
def test_duplicate_national_id_returns_400(api, new_offender, cleanup):
    """TC-20 | FR-03, API-03"""
    response = api.create_offender(valid_offender(nationalId=new_offender["nationalId"]))
    remember(response, cleanup)
    assert response.status_code == 400


@pytest.mark.xfail(reason="BUG-06: future date of birth accepted")
def test_future_date_of_birth_returns_400(api, cleanup):
    """TC-21 | FR-03, API-03"""
    next_year = (date.today() + timedelta(days=365)).isoformat()  # always in the future, whenever the test runs
    response = api.create_offender(valid_offender(dateOfBirth=next_year))
    remember(response, cleanup)
    assert response.status_code == 400


@pytest.mark.xfail(reason="BUG-07: invalid riskLevel/status values accepted")
@pytest.mark.parametrize("field, value", [
    ("riskLevel", "Extreme"),   # allowed: Low / Medium / High
    ("status", "Sleeping"),     # allowed: Active / Inactive
])
def test_invalid_enum_value_returns_400(api, cleanup, field, value):
    """TC-22 | FR-03, API-03"""
    response = api.create_offender(valid_offender(**{field: value}))
    remember(response, cleanup)
    assert response.status_code == 400


@pytest.mark.xfail(reason="BUG-08: unknown offender returns 200 instead of 404")
def test_unknown_offender_returns_404(api):
    """TC-23 | API-02"""
    assert api.get_offender(999999).status_code == 404


@pytest.mark.xfail(reason="BUG-11: trail is ordered by id, not by timestamp")
def test_trail_is_chronological(api):
    """TC-32 | API-04, FR-07"""
    trail = api.get_trail(DAVID_COHEN_ID).json()
    timestamps = [point["timestamp"] for point in trail]
    assert timestamps == sorted(timestamps)


@pytest.mark.xfail(reason="BUG-10: deleting an offender leaves its trail points")
def test_delete_offender_removes_trail(api, new_offender):
    """TC-30 | FR-05, API-05"""
    api.add_location(new_offender["id"], valid_location())
    api.delete_offender(new_offender["id"])
    response = api.get_trail(new_offender["id"])
    assert response.status_code == 404 or response.json() == []


@pytest.mark.xfail(reason="BUG-13: location values are not validated")
@pytest.mark.parametrize("field, value", [
    ("lat", 91),
    ("speedKmh", -1),
    ("batteryPct", 101),
    ("signal", 6),
])
def test_invalid_location_returns_400(api, new_offender, field, value):
    """TC-38..TC-41 | FR-10, API-03"""
    response = api.add_location(new_offender["id"], valid_location(**{field: value}))
    assert response.status_code == 400
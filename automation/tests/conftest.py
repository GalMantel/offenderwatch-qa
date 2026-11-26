import pytest

from api.client import OffenderApi, valid_offender


@pytest.fixture(scope="session")
def api(base_url):
    return OffenderApi(base_url)


@pytest.fixture
def cleanup(api):
    """Tests append ids of offenders they created; they are deleted after the test."""
    ids = []
    yield ids
    for offender_id in ids:
        api.delete_offender(offender_id)


@pytest.fixture
def new_offender(api, cleanup):
    """A fresh, valid offender created for one test and deleted afterwards."""
    response = api.create_offender(valid_offender())
    assert response.status_code == 201, response.text
    offender = response.json()
    cleanup.append(offender["id"])
    return offender
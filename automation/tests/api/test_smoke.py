import pytest

pytestmark = pytest.mark.api


def test_api_is_reachable(api):
    """Smoke: the target environment is up before the real tests run."""
    assert api.get_stats().status_code == 200

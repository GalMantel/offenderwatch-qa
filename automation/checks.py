import pytest


def require(condition, message):
    """Check a test's precondition (setup step), not the requirement under test.

    Known-bug tests are marked xfail(raises=AssertionError), so only a failed `assert` on the
    PRD behaviour counts as the known bug. A broken precondition must NOT be swallowed as an
    expected failure: pytest.fail raises a different exception type, so it is reported as a
    real FAILED that someone has to investigate.
    """
    if not condition:
        pytest.fail(f"Precondition failed: {message}", pytrace=False)

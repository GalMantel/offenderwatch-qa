# Root conftest: loads the test-management platform reporter (Part 5).
# The plugin does nothing unless PLATFORM_URL is set, so plain `pytest` runs are unchanged.
pytest_plugins = ["platform_reporter"]

import uuid
from datetime import datetime, timezone

import requests

SEED_IDS = set(range(1, 12))  # the 11 original offenders - never delete

# Functions called with every response this client receives (request + response).
# Empty by default. The test-management platform plugin (platform_reporter.py) adds one to
# record request/response evidence and register created test data. Tests are unaffected.
response_observers = []


def _notify_observers(response, *args, **kwargs):
    for observer in response_observers:
        observer(response)
    return response


class OffenderApi:
    def __init__(self, base_url):
        self.api = f"{base_url.rstrip('/')}/api"
        self.session = requests.Session()
        self.session.hooks["response"].append(_notify_observers)

    def list_offenders(self, search=None, page=1, page_size=5):
        params = {"page": page, "pageSize": page_size}
        if search is not None:
            params["search"] = search
        return self.session.get(f"{self.api}/offenders", params=params)

    def get_offender(self, offender_id):
        return self.session.get(f"{self.api}/offenders/{offender_id}")

    def create_offender(self, payload):
        return self.session.post(f"{self.api}/offenders", json=payload)

    def update_offender(self, offender_id, payload):
        return self.session.put(f"{self.api}/offenders/{offender_id}", json=payload)

    def delete_offender(self, offender_id):
        if offender_id in SEED_IDS:
            raise ValueError(f"Refusing to delete seeded offender {offender_id}")
        return self.session.delete(f"{self.api}/offenders/{offender_id}")

    def get_trail(self, offender_id):
        return self.session.get(f"{self.api}/offenders/{offender_id}/trail")

    def add_location(self, offender_id, payload):
        return self.session.post(f"{self.api}/offenders/{offender_id}/locations", json=payload)

    def get_stats(self):
        return self.session.get(f"{self.api}/stats")


def unique_national_id():
    return str(uuid.uuid4().int)[:9]


def valid_offender(**changes):
    data = {"firstName": "QA", "lastName": "Auto", "nationalId": unique_national_id(),
            "dateOfBirth": "1990-03-15", "riskLevel": "Medium", "status": "Active"}
    data.update(changes)
    return data


def valid_location(**changes):
    data = {"timestamp": datetime.now(timezone.utc).isoformat(),
            "lat": 32.08, "lon": 34.78, "speedKmh": 10, "batteryPct": 50, "signal": 3}
    data.update(changes)
    return data
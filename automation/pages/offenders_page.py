import re

from playwright.sync_api import Page


class OffendersPage:
    def __init__(self, page: Page, base_url: str):
        self.page = page
        self.url = base_url.rstrip("/") + "/"
        self.search_box = page.get_by_role("textbox", name="Search name or national ID…")
        self.next_button = page.get_by_role("button", name="Next ›")
        self.latest_reading = page.get_by_text("Latest reading")

    def open(self):
        self.page.goto(self.url)
        self.page.wait_for_load_state("networkidle")

    def search(self, text):
        self.search_box.fill(text)
        self.page.wait_for_load_state("networkidle")

    def offender_cell(self, last, first):
        return self.page.get_by_role("cell", name=f"{last}, {first}")

    def offender_row(self, last, first):
        return self.page.get_by_role("row", name=re.compile(re.escape(f"{last}, {first}")))

    def select_offender(self, last, first):
        self.offender_cell(last, first).click()
        self.page.wait_for_load_state("networkidle")

    def count_pages(self, limit=50):
        pages = 1
        while self.next_button.is_enabled() and pages < limit:
            self.next_button.click()
            self.page.wait_for_load_state("networkidle")
            pages += 1
        return pages

    def battery_reading(self, battery_pct):
        return self.page.get_by_text(f"{battery_pct}% battery", exact=True)

    def trail_row(self, battery_pct):
        """The point's own row in the trail table (its BATTERY cell shows e.g. '77%')."""
        return self.page.get_by_role("row").filter(
            has=self.page.get_by_role("cell", name=f"{battery_pct}%", exact=True))

    def edit_offender(self, last, first, **new_values):
        self.offender_row(last, first).get_by_role("button", name=re.compile("Edit", re.I)).click()
        if "first_name" in new_values:
            self.page.get_by_label("First name").fill(new_values["first_name"])
        # networkidle is already reached after the first page load, so it would not wait here.
        # Wait for the actual PUT response instead, so the caller can safely read the saved data.
        with self.page.expect_response(
            lambda r: r.request.method == "PUT" and "/api/offenders/" in r.url
        ):
            self.page.get_by_role("button", name="Save").click()
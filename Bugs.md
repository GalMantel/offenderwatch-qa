# OffenderWatch — Bug Reports

Environment for all reports: `https://svcdemoaz.puremonitor.supercom.com/AQApplication/Gal` unless stated otherwise.
Summary table (dashboard input): [automation/docs/bugs.csv](automation/docs/bugs.csv).

| ID | Title | Severity | Priority | Requirement | Layer | Status |
|---|---|---|---|---|---|---|
| BUG-01 | totalPages rounded down; last offenders unreachable | High | High | FR-01, API-01 | API | Open |
| BUG-02 | Search is case-sensitive | Medium | High | FR-02, API-01 | API | Open |
| BUG-03 | UI displays dates of birth one month earlier than stored | High | High | FR-06 | UI | Open |
| BUG-04 | Required last name / national ID not enforced | High | High | FR-03, API-03 | API + UI | Open |
| BUG-05 | Duplicate national ID accepted | High | High | FR-03, API-03 | API | Open |
| BUG-06 | Future date of birth accepted | Medium | Medium | FR-03, API-03 | API | Open |
| BUG-07 | Invalid risk level / status values accepted | Medium | Medium | FR-03, API-03 | API | Open |
| BUG-08 | Unknown offender returns 200 instead of 404 | Medium | Medium | API-02 | API | Open |
| BUG-09 | Any edit silently resets risk level to Low | Critical | High | FR-04, API-03 | UI + API | Open |
| BUG-10 | Delete does not remove trail points (orphan data) | High | High | FR-05, FR-11, API-05 | API / Data | Open |
| BUG-11 | Trail not in chronological order (API, table, map) | High | High | API-04, FR-07 | API | Open |
| BUG-12 | Latest reading shows the oldest point | High | High | FR-09 | UI | Open |
| BUG-13 | API accepts invalid location values | High | High | FR-10, API-03 | API | Open |
| BUG-14 | UI add-location form accepts invalid values | High | High | FR-10 | UI | Open |
| BUG-15 | Offender page crashes when signal > 5 | Critical | High | FR-07, FR-08, FR-09 | UI | Open |
| BUG-16 | PUT accepts invalid offender data (no validation on edit) | High | High | API-03, FR-03, FR-04 | API | Open |

---

## BUG-01: Paging returns totalPages rounded down; last offenders unreachable from the list

- **Severity:** High · **Priority:** High
- **Requirement:** FR-01, API-01
- **Environment:** `/AQApplication/Gal`, 12 offenders
- **Layer:** API (back end)

**Steps to reproduce**
1. Have 12 offenders in the system (11 seeded plus 1 created).
2. Open the offender list in the UI.
3. Call `GET /api/offenders?page=1&pageSize=5`.
4. Call `GET /api/offenders?page=3&pageSize=5`.

**Expected:** `totalPages = ceil(12/5) = 3`. The UI pager shows 3 pages, and all 12 offenders can be reached.

**Actual:** `totalPages = 2`, and the UI shows only 2 pages (10 offenders). Page 3 does exist in the API and returns 2 offenders (Peretz, test), but the UI offers no way to reach it. The only way to find them is through search.

**Layer evidence:** The API response itself has `total: 12, totalPages: 2`, which is mathematically inconsistent. The UI just shows what the API returns, and the page=3 data exists. So the defect is in the API's totalPages calculation (floor instead of ceiling), not in the UI.

Response of `GET /api/offenders?page=3&pageSize=5`:

```json
{"items":[{"id":3,"firstName":"Michael","lastName":"Peretz","nationalId":"301287465","dateOfBirth":"1975-06-04","riskLevel":"High","status":"Active","createdAt":"2026-06-03T10:15:00.000Z"},{"id":178,"firstName":"gal","lastName":"test","nationalId":"123456789","dateOfBirth":"1997-02-14","riskLevel":"Low","status":"Active","createdAt":"2026-11-24T17:54:37.0874511Z"}],"total":12,"page":3,"pageSize":5,"totalPages":2}
```

**Status:** Open

---

## BUG-02: Search is case-sensitive; lowercase/uppercase queries return no results

- **Severity:** Medium · **Priority:** High
- **Requirement:** FR-02, API-01
- **Environment:** `/AQApplication/Gal`
- **Layer:** API (back end)

**Steps to reproduce**
1. In the UI, search for `Amar` → Noa Amar is found.
2. Search for `amar` → no results.
3. Search for `AMAR` → no results.
4. Search for `noa` → no results (while `Noa` works).
5. Call `GET /api/offenders?search=amar`.

**Expected:** Search is case-insensitive (FR-02). `amar`, `AMAR`, `Amar` and `noa` all return Noa Amar.

**Actual:** Only the exact capitalization matches. The API returns `{"items":[],"total":0}` for `search=amar`, and `total: 1` for `search=Noa`.

**Layer evidence:** The API response for a lowercase query is already empty, so the UI has nothing to show. The filtering in the back end compares case-sensitively.

**Status:** Open

---

## BUG-03: UI displays every date of birth one month earlier than the stored value

- **Severity:** High · **Priority:** High
- **Requirement:** FR-06
- **Environment:** `/AQApplication/Gal`
- **Layer:** UI (front end)

**Steps to reproduce**
1. Create an offender with date of birth 15/03/1990 (QA Date, ID 900000020).
2. Look at the date of birth in the offender list.
3. Call `GET /api/offenders/185`.

**Expected:** The UI shows 15/03/1990, matching the stored value (FR-06).

**Actual:** The UI shows 15/02/1990. It happens for every date of birth, in the offender list and in the offender header. For example, David Cohen's stored `1982-03-07` is shown as 07/02/1982 (see the [BUG-11 screenshot](docs/evidence/BUG-11-map-zigzag.png)).

**Scope:** Trail timestamps are displayed correctly. David Cohen's point stored at `2026-08-09T11:29Z` shows as 09/08/2026, and a point added on 2026-11-26 shows as 26/11/2026 (see the [BUG-14 screenshot](docs/evidence/BUG-14-network-payload.png)). Only the date-of-birth formatting is wrong.

**Layer evidence:**

| Step | Value |
|---|---|
| POST payload sent by the UI | `"dateOfBirth": "1990-03-15"` ✅ |
| POST response | `"1990-03-15"` ✅ |
| `GET /api/offenders/185` | `"1990-03-15"` ✅ |
| UI display | `15/02/1990` ❌ |

The data is correct at every API step. Only the UI rendering subtracts a month, which is likely a 0-based JavaScript month (`getMonth()`) used without +1.

**Impact:** Operators see the wrong date of birth for every offender. That can lead to misidentification. It also hides the real values when someone checks a record by eye.

**Status:** Open

---

## BUG-04: Required fields last name and national ID are not enforced on create

- **Severity:** High · **Priority:** High
- **Requirement:** FR-03, API-03
- **Environment:** `/AQApplication/Gal` (also reproduced on `/AQApplication`)
- **Layer:** API (server) + UI (client). Both layers accept the invalid input.

**Steps to reproduce**
1. UI: Open Add offender, fill all fields validly except Last name (empty), click Save.
2. UI: Repeat with National ID empty instead.
3. API: `POST /api/offenders` with `"lastName": ""` (all other fields valid).
4. API: `POST /api/offenders` with `"nationalId": ""` (all other fields valid).

**Expected:** Each attempt is rejected with a clear error (UI) / HTTP 400 (API). Nothing is saved.

**Actual:** All attempts are saved. The UI shows no error; the API returns 201 Created.

**Layer evidence:**
- POST with `"lastName": ""` → 201 Created, id 188 (stored with `lastName ""`)
- POST with `"nationalId": ""` → 201 Created, id 189 (stored with `nationalId ""`)
- POST with `"firstName": ""` → 400 Bad Request `{"error": "First name is required."}`
- On `/AQApplication` the same API also returned 201 for empty lastName / nationalId (ids 1610, 1611), so the behavior is identical across environments.

Server-side required-field validation exists, but only for firstName. lastName and nationalId, which are equally required by FR-03, are missing from it. The UI has the same gap.

**Impact:** Offenders without a last name or national ID cannot be reliably identified or searched.

**Status:** Open

---

## BUG-05: Duplicate national ID is accepted on create

- **Severity:** High · **Priority:** High
- **Requirement:** FR-03, API-03
- **Environment:** `/AQApplication/Gal`
- **Layer:** API (no uniqueness check on the server). The UI submits the request and shows no error.

**Steps to reproduce**
1. Confirm Noa Amar exists with national ID 205432198.
2. UI: Create an offender with national ID 205432198 (other fields valid).
3. API: `POST /api/offenders` with `"nationalId": "205432198"` (other fields valid).
4. `GET /api/offenders?search=205432198`

**Expected:** Rejected with an "already exists" error / HTTP 400. Nothing is saved.

**Actual:** Saved. POST returns 201 Created, id 190 (`nationalId "205432198"`). The search returns 2 offenders sharing the same national ID.

**Impact:** National ID no longer identifies a single person. Searching by ID returns multiple people.

**Status:** Open

---

## BUG-06: Date of birth in the future is accepted on create

- **Severity:** Medium · **Priority:** Medium
- **Requirement:** FR-03, API-03
- **Environment:** `/AQApplication/Gal`
- **Layer:** API (no date-of-birth validation on the server). The UI date picker also allows future dates.

**Steps to reproduce**
1. UI: Create an offender with DOB 01/06/2027 (name "t t", national ID 900000021).
2. API: `POST /api/offenders` with `"dateOfBirth": "2027-06-01"` (other fields valid).

**Expected:** Rejected, because DOB must be in the past. HTTP 400.

**Actual:** Saved. POST returns 201 Created, id 191 (`dateOfBirth "2027-06-01"`). The UI shows it as 01/05/2027 because of BUG-03.

**Status:** Open

---

## BUG-07: API accepts invalid risk level and status values

- **Severity:** Medium · **Priority:** Medium
- **Requirement:** FR-03, API-03
- **Environment:** `/AQApplication/Gal`
- **Layer:** API

**Steps to reproduce**
1. Send `POST /api/offenders` with all fields valid, but `"riskLevel": "Extreme"`.
2. Send `POST /api/offenders` with all fields valid, but `"status": "Sleeping"`.

**Expected:** HTTP 400 with an error message. Only Low/Medium/High and Active/Inactive are allowed.

**Actual:** HTTP 201 Created. Both records are saved with the invalid values (ids 192, 193).

**Layer evidence:** The UI dropdowns only offer the allowed values, so the UI cannot produce this. The request goes straight to the API, which stores it, so the missing check is server-side. Any client that calls the API directly can save invalid data.

**Status:** Open

---

## BUG-08: API returns 200 instead of 404 for an offender that does not exist

- **Severity:** Medium · **Priority:** Medium
- **Requirement:** API-02
- **Environment:** `/AQApplication/Gal` (re-verified 2026-11-26)
- **Layer:** API

**Steps to reproduce**
1. Send `GET /api/offenders/999999` (an id that doesn't exist).
2. Send `GET /api/offenders/999999/trail`.

**Expected:** HTTP 404 Not Found for both.

**Actual:**
1. HTTP 200 with an empty body (0 bytes).
2. HTTP 200 with an empty list `[]`.

**Layer evidence:** The status code is chosen by the server; no UI is involved. A client cannot tell "offender does not exist" from "offender has no data". By contrast, `POST /api/offenders/999999/locations` correctly returns 404 (TC-42), so the not-found handling exists but is missing on the two GET endpoints.

**Status:** Open

---

## BUG-09: Any edit silently resets the offender's risk level to Low

- **Severity:** Critical · **Priority:** High
- **Requirement:** FR-04, API-03
- **Environment:** `/AQApplication/Gal`, offender id 194
- **Layer:** UI (main cause), plus API (contributing)

**Steps to reproduce**
1. Have an offender with risk level High (id 194).
2. Click Edit, change only first name, date of birth and status (don't touch Risk level), and click Save.
3. Call `GET /api/offenders/194`.

**Expected:** First name, date of birth and status are updated. Risk level stays High, because unchanged fields must keep their values (FR-04).

**Actual:** The 3 edited fields are saved correctly, but risk level becomes Low. Also, changing risk level from Low to High in the form is never saved.

**Layer evidence:**
- The UI PUT payload never contains `riskLevel`, whether or not it was changed. → UI bug
- The same PUT sent directly to the API with `riskLevel: "High"` → saved correctly (200). The API works when the field is sent.
- When `riskLevel` is missing, the API silently sets it to Low instead of keeping the old value or returning 400. → API contributing issue (API-03: an incomplete payload should be rejected, not defaulted)

**Impact:** Every routine edit (a name fix, a status change) downgrades High-risk offenders to Low without any warning. Operators would under-monitor dangerous offenders. This is why the severity is Critical.

**Status:** Open

---

## BUG-10: Deleting an offender does not delete their trail points (orphan data)

- **Severity:** High · **Priority:** High
- **Requirement:** FR-05, FR-11, API-05
- **Environment:** `/AQApplication/Gal`
- **Layer:** API / data (the delete doesn't cascade to location points)

**Steps to reproduce**
1. Create an offender (id 194) and add 2 location points (ids 217, 218). Stats: 218 points.
2. Delete the offender and confirm.
3. Call `GET /api/stats`.
4. Call `GET /api/offenders/194/trail`.

**Expected:** The offender and both points are removed. `totalLocationPoints` goes back to 216. The trail returns 404.

**Actual:**
- The offender is removed from the list. ✅
- `totalLocationPoints` stays at 218. ❌
- `GET /api/offenders/194/trail` still returns both points (ids 217, 218, `offenderId: 194`). ❌

**System-wide check:** `/api/stats` reports `totalLocationPoints: 259`, but summing `GET /api/offenders/{id}/trail` over all 25 existing offenders gives only 151. 108 points belong to deleted offenders and are still stored and counted. Offender and Active counts are correct (25/25, 22/22).

**Scale:** Scanning offender ids 1–200 found 52 deleted offenders whose trail points are still stored (108 points in total, including 94 from deletions made before this test session). Every deleted offender with points kept them, so the defect is systematic, not intermittent. All 11 seeded offenders (ids 1–11) are intact.

**Layer evidence:** The stats counter is correct: the points really are still stored, and the API returns them. So the defect is in the delete operation, which removes only the offender row and not its location data.

**Impact:** Location data of deleted offenders stays in the system. That's a data-retention and privacy issue, and the trail point totals are inflated.

**Status:** Open

---

## BUG-11: Trail points are not returned or displayed in chronological order

- **Severity:** High · **Priority:** High
- **Requirement:** API-04, FR-07
- **Environment:** `/AQApplication/Gal`, offender David Cohen (id 1)
- **Layer:** API (main), with the UI also not sorting

**Steps to reproduce**
1. Call `GET /api/offenders/1/trail`.
2. In the UI, select David Cohen and look at the trail table.

**Expected:** Points are ordered oldest → newest, in both the API and the table (and the map line).

**Actual:**
- Points are ordered by id, not by time. The API order is 11:29, 07:10, 10:21, 06:44… (UTC). The UI table shows exactly the same mixed order (14:29, 10:10, 13:21… local).
- The map line connects points in the same unsorted order, producing a zigzag "star" pattern that crosses itself many times instead of following a path.

![David Cohen's trail: unsorted table and zigzag map line](docs/evidence/BUG-11-map-zigzag.png)

*Screenshot: [docs/evidence/BUG-11-map-zigzag.png](docs/evidence/BUG-11-map-zigzag.png), captured 2026-11-26. Table rows go 14:29, 10:10, 13:21, 09:44… and the map line crosses itself.*

**Layer evidence:** The API response is already unsorted, so the API is violating API-04. The UI just displays the API's order and doesn't sort either. The real chronological order is confirmed by the battery, which drops steadily from 87% (06:00) to 68% (11:29).

**Impact:** The table and the map line don't show the offender's real movement path. The line jumps back and forth.

**Status:** Open

---

## BUG-12: "Latest reading" shows the oldest trail point, not the most recent

- **Severity:** High · **Priority:** High
- **Requirement:** FR-09
- **Environment:** `/AQApplication/Gal`, offender David Cohen (id 1)
- **Layer:** UI

**Steps to reproduce**
1. Select David Cohen.
2. Look at the "Latest reading" panel and "Last seen".
3. Compare with `GET /api/offenders/1/trail`.

**Expected:** The panel shows the newest point (id 1, 11:29 UTC): 23 km/h, 68%, signal 1. Last seen is 14:29.

**Actual:** The panel shows 38.4 km/h, 87%, signal 4, which is the oldest point (id 7, 06:00 UTC). Last seen correctly shows 14:29. The panel contradicts itself.

**Layer evidence:** The API returns all points with correct values. The UI picks the right point for "Last seen" but the wrong one (the oldest) for speed, battery and signal. So the selection logic in the UI is wrong.

Visible in the BUG-11 screenshot ([docs/evidence/BUG-11-map-zigzag.png](docs/evidence/BUG-11-map-zigzag.png)): the panel shows 38.4 km/h, 87%, 4/5 next to "Last seen: 14:29", while the 14:29 row in the trail table shows 23 km/h, 68%, 1/5.

**Impact:** Operators see outdated battery and signal values. A device that's running low looks healthy.

**Status:** Open

---

## BUG-13: API accepts location points with invalid coordinates, speed, battery and signal

- **Severity:** High · **Priority:** High
- **Requirement:** FR-10, API-03
- **Environment:** `/AQApplication/Gal`, offender id 197 (Loc Test2)
- **Layer:** API (no server-side validation on `POST /api/offenders/{id}/locations`)

**Steps to reproduce**
1. Send `POST /api/offenders/197/locations` with a valid point, changing one field each time to:
   - `lat`: 90.0001 and -91
   - `lon`: 180.5 and -181
   - `speedKmh`: -1
   - `batteryPct`: -1 and 101
   - `signal`: 0 and 6
2. Call `GET /api/offenders/197/trail`.

**Expected:** Each invalid request is rejected with HTTP 400 and an error. Only the 3 valid points are stored.

**Actual:** All 9 invalid requests return 201 Created. The trail has 12 points instead of 3.

**Layer evidence:** The API itself returns 201 and stores the data, so validation is missing on the server. The valid edge values (lat ±90, lon ±180, battery 0/100, signal 1/5) are correctly accepted, which shows the problem is missing validation, not a wrong range.

**Impact:** Impossible positions and readings (battery 101%, signal 6, latitude beyond the pole) end up in the offender's trail. This corrupts the map, the "Latest reading" panel and the statistics.

**Status:** Open

---

## BUG-14: Add-location form in the UI accepts invalid values

- **Severity:** High · **Priority:** High
- **Requirement:** FR-10
- **Environment:** `/AQApplication/Gal`, offender UI Loc (id 198)
- **Layer:** UI (no client-side validation). Together with BUG-13 (API), invalid data is accepted at both layers.

**Steps to reproduce**
1. Select offender UI Loc and click **+ Add location**.
2. Enter valid values (lat 32.08, lon 34.78, speed 10, battery 50, signal 3), but change one field to an invalid value, then Save.
3. Repeat for each invalid value: latitude 91, longitude 181, speed −1, battery 101, signal 6.
4. Call `GET /api/offenders/198/trail`.

**Expected:** Each attempt is rejected with a clear error message, and nothing is saved (FR-10).

**Actual:** All 5 were saved with no error. The trail contains points 255–259 with exactly these invalid values.

**Layer evidence:**
- The form showed no error for any of the 5 entries, so no client-side check ran.
- `GET /api/offenders/198/trail` returns points 255–259 holding exactly the values typed (lat 91, lon 181, speed −1, battery 101, signal 6). For them to be stored, the form must have sent them unchanged to the API: the UI neither blocked nor corrected them.
- This is a separate defect from BUG-13: FR-10 requires the operator to be told the value is invalid. Even after the API is fixed, the form must show a clear message rather than leave the operator with a raw server error.
- Network capture (repeated 2026-11-26 with battery 101, so the page does not crash as in BUG-15): the form's `POST .../locations` request carries `batteryPct: 101` unchanged, and the trail table then lists point 548 with **101%**.

![Add-location form sends battery 101; the point is stored](docs/evidence/BUG-14-network-payload.png)

**Status:** Open

---

## BUG-15: Offender page crashes (blank screen) when a trail point has signal above 5

- **Severity:** Critical · **Priority:** High
- **Requirement:** FR-07, FR-08, FR-09
- **Environment:** `/AQApplication/Gal`, offenders UI Loc (id 198) and Loc Test2 (id 197)
- **Layer:** UI (rendering crash). The trigger is invalid data that the API accepts (BUG-13, BUG-14).

**Steps to reproduce**
1. Add a location point with signal = 6 to an offender (the UI and the API both accept it).
2. Click the offender in the list.
3. Open DevTools → Console.

**Expected:** The offender's map, trail table and latest reading are displayed. Invalid data must never crash the page.

**Actual:** The page shows nothing: no map, no trail table, no Latest reading panel. The Console shows:

```
Uncaught RangeError: Invalid count value: -1
    at String.repeat (<anonymous>)
```

**Layer evidence:**
- Network: `GET /api/offenders/198/trail` returns 200 with all the data, so the API responds correctly.
- The trail contains point 259 with `"signal": 6`.
- The UI draws signal bars as `5 − signal` empty bars. 5 − 6 = −1, and `repeat(-1)` throws, which crashes the page.
- Offenders without such a point (e.g. David Cohen) display normally.

**Impact:** A single bad reading, from a device or a wrong manual entry, makes the offender impossible to monitor. The operator loses the map, the trail and the battery/signal information completely.

**Status:** Open

---

## BUG-16: PUT /api/offenders/{id} accepts invalid data; edits bypass every validation rule

- **Severity:** High · **Priority:** High
- **Requirement:** API-03 ("POST/PUT endpoints enforce the same validation rules"), FR-03, FR-04
- **Environment:** `/AQApplication/Gal`, offender id 918 (created for this test, deleted afterwards), verified 2026-11-26
- **Layer:** API (no validation on the update endpoint)

**Steps to reproduce**
1. Create an offender with valid data (`POST /api/offenders`), and a second one to borrow its national ID.
2. Send `PUT /api/offenders/918` with the offender's full current payload, changing one field each time to an invalid value:
   - `firstName: ""`
   - `lastName: ""`
   - `nationalId: ""`
   - `nationalId:` the second offender's national ID (duplicate)
   - `dateOfBirth: "2099-01-01"` (future)
   - `riskLevel: "Extreme"`
   - `status: "Sleeping"`
3. After each request, call `GET /api/offenders/918`.

**Expected:** HTTP 400 with an error description for each request, and the stored offender unchanged (API-03, FR-03).

**Actual:** All 7 requests return **200 OK**, and each invalid value is stored. For example, after the first request the offender has `firstName: ""`, and after the last one `status: "Sleeping"`.

**Layer evidence:**

| Invalid value | `POST` (create) | `PUT` (update) |
|---|---|---|
| `firstName: ""` | **400** `"First name is required."` | 200, stored |
| `lastName: ""` | 201 (BUG-04) | 200, stored |
| `nationalId: ""` | 201 (BUG-04) | 200, stored |
| duplicate `nationalId` | 201 (BUG-05) | 200, stored |
| future `dateOfBirth` | 201 (BUG-06) | 200, stored |
| `riskLevel: "Extreme"` | 201 (BUG-07) | 200, stored |
| `status: "Sleeping"` | 201 (BUG-07) | 200, stored |

The first row isolates the defect. Create rejects an empty first name, so the server has a rule for it, but update does not apply that rule. Update is a separate code path with no validation at all, so fixing BUG-04..BUG-07 on create would not fix it. The not-found handling of the same endpoint works (`PUT /api/offenders/999999` → 404), so the request reaches the update logic and is accepted there.

**Impact:** Any client, or a future change to the edit form, can blank out an offender's name or national ID, duplicate another person's ID, or set a risk level and status the console does not understand. Create-time validation gives no protection, because every record can be edited into an invalid state afterwards.

**Status:** Open

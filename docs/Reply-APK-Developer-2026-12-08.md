# Reply to the APK developer: V2 check of 8 December (CORETEAM)

DRAFT. Items marked **[TO CONFIRM]** need a decision from the business before this is sent.
Points 1, 2 and 4 were fixed on CLASSICDEV on 08-Dec-2026 (`sql\test\09_coreteam_dewn_masters.sql`) and checked through API 1 and API 2.

Thank you for the check. We repeated it from our side with the same login (MVC, LOCA BSP / UNIT DEWN) and got the same results.
Most of the points come from the test data and setup in our test database, not from the app or the API.

## 1. Shift: 500 ORA-00904

Cause: the Shift item was set to filter by year, and the shift table has no year column. We switched the year filter off for Shift.
`GET /mobile/v1/masters/shift` now returns the shift list (for DEWN: G, General Shift, staff). It also sends the shift times:
`SHIFT_START_FROM`, `SHIFT_END_AT` and `SHIFT_GRACE_PERIOD` (text in the form `10.00` = 10:00).
There is no shift for workers (PTYPE W) yet. Please handle a list with no shift for a worker type without an error.
From the next API 2 update, a master whose table has no year column (such as Shift) is never filtered by year, whatever its setup says.

## 2. Hazira Type, Tea Estate and Moisture

The test company had no rows for BSP / DEWN in these masters, and the moisture table did not exist in its test schema. We added test data:
- **tea-estate**: B1, B2, C1, D1, L1 (the estates that the BSP / DEWN divisions point to), for workers (W) and staff (S).
- **hazira-type**: N1 Normal, C1 Extra, O1 Overtime, for W and S.
- **moisture**: one row per estate, effective 01-04-2026. It is now in `GET /mobile/v1/plan` (seq 140) and is read with
  `GET /mobile/v1/masters/moisture`.

These are **test values**, not Dewan's real figures (moisture 1%, tare 0.200, round-off 0.5).

## 3. Supervisor login

**No.** API 1 checks only the company login (CORETEAM). It does not check each supervisor's user ID or password.
- There will be **no user-login master on the phone**. We never send user lists, passwords or password hashes to the phone.
  Any check of a supervisor happens on our server.
- API 2 can check the supervisor's ERP user ID: the app sends it in the header `x-app-user` on `POST /mobile/v1/auth/token`.
  API 2 then checks that the user exists (USER_JAG) and has access to this company (USER_SCHEMA_LINK). If not, the reply is
  403 `user-not-allowed` or 403 `no-schema-access`. This check is switched **off** for the test company today, so `appUser` comes back `null`.
- **[TO CONFIRM]** Whether the supervisor's **password** is also checked at sign-in, and how. This is still being decided.
  Until then, please send `x-app-user` and do not build a local password check.

## 4. Staff (PTYPE S) and KMCD

The 154 staff of BSP were saved without a unit, so the DEWN filter left them out. We moved them to DEWN. **Every staff row has a KMCD.**
For workers (PTYPE W), KMCD is usually blank: only 62 of the DEWN workers have one. This is expected. As agreed, the supervisor then picks
the job from the Kamjari master. The first 5,000 rows had none because they were test rows (point 5).

## 5. Employee size (106,368 rows) **[TO CONFIRM]**

Yes. The 100,002 rows in division AN01 (and 2,354 in B201) are bulk test rows. Our team added them between September and November to
test paging. The real Dewan workers number about 4,000 (divisions D101 to D104). We will remove the test rows once you confirm paging works
(`?offset=&limit=`, up to 20,000 a page).

The server limits every master to the phone's own company (LOCA + UNIT, here BSP / DEWN). It does **not** yet limit a phone to one estate.
**[TO CONFIRM]** Proposal: the office enters the estate on the phone's machine row (M_MACHINE), and API 2 then sends only that estate's
divisions, deks, sardars, sections and workers. Please tell us if the app also needs a supervisor to switch between estates on one phone.

## 6. `deviceSecret` in appConfig

It belongs to a different way of signing in (`/gateway/v1/activate`), where every customer uses the same APK login plus a one-time activation
code. With that method, the phone keeps the secret in the Android Keystore and sends it in `x-device-secret` to `/gateway/v1/renew`.
**You sign in with `/gateway/v1/provision` (the CORETEAM login), so `deviceSecret` is always `null`. Ignore it.**
We will tell you in writing if the sign-in method changes.

## Device ID

Agreed: Android's own ID (ANDROID_ID) is the right choice. Your phone's ID `F2FF 51F2 157F 814D` is registered as machine MOB001 and passes.
API 2 ignores spaces, dashes and upper / lower case in the ID. Since Android 8 this ID also depends on the key the APK is signed with.
So a debug build and the release build give **different IDs on the same phone**. Please register the ID that the release build shows.

## In writing, as discussed on Friday

### Moisture formula **[TO CONFIRM: rounding]**
Use the moisture row for the tea estate with the latest `EFF_DATE` on or before the entry date.
- moisture (kg) = gross x `MOISTURE_PER` / 100
- net = gross - moisture - `TARE_WEIGHT`, then rounded **down** to the `ROUND_OFF` step.
- Example (test values): gross 3.680, moisture 1% = 0.037, tare 0.200, so net = 3.443, rounded down to 0.5 = 3.000. Weights use 3 decimals.
- **[TO CONFIRM]** No row for the estate: moisture 0 and tare 0? Is the moisture amount rounded before it is taken off?
  Do `PRECISION`, `NET_KG_ROFF`, `ROFF_TYPE`, `STD_DEDUCTION` and `BT_TOLERANCE` change the result?

### LOCA / UNIT in import-eye
**Do not send them.** API 2 fills LOCA and UNIT from the company the phone is signed in for. A row that has them is refused as "unknown field".

### Time in / time out
- import-eye fields: `starttime` (time in) and `endtime` (time out), format `HH:mm` (24-hour, for example `08:05`, `17:30`). Both are optional.
- The shift times are now in the Shift master (point 1).
- **[TO CONFIRM]** Which Division field switches time in / out on for staff.

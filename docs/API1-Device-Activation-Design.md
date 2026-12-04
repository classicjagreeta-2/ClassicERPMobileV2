# API 1 - one APK, many customers, many phones: design and line-by-line explanation

Status: implemented in code, built, unit tests pass (38). **Not yet run against a database**: run `sql\11_device_activation.sql` and test the calls (section 8) before go-live.

Files covered (line numbers are those of the files as committed with this document):

| File | What it holds |
|---|---|
| `sql\11_device_activation.sql` | the three new tables, one new column, sequences, indexes |
| `src\Mobile.Common\DeviceRepository.cs` | all database work for codes and phones, the failure counter |
| `src\Mobile.Gateway\Program.cs` | API 1: settings, the five public calls, the three admin calls, the config builder |

---

## 1. The problem and the idea

Every customer's phone runs the **same APK**, and the APK contains **one** app username, password and API key. Because every phone sends the same three values, they cannot say *which customer* or *which phone* is calling, and anyone can extract them from the APK. So:

* The shared login is only a **front gate**: it allows nothing except the call `/activate`, and `/activate` still needs a second thing the APK does not contain.
* The customer is identified by a **one-time activation code** that the office gives to that customer's user.
* After activation, each phone has its **own secret** (made by the server, kept in the phone's secure store). It is used for every later call (`/renew`, `/reset`). The shared login is not used again.

```
OFFICE      admin call (key + allowed address)  -> activation code  K7M2P-9XQ4T   (valid 48 h, one use, tied to ONE customer)
PHONE       /activate  shared login + device id + code  -> config + deviceSecret   (code is now used up; phone is registered)
PHONE       /renew     device id + deviceSecret  (about every 30 days)             -> new config
PHONE       /reset     device id + deviceSecret                                    -> new config + NEW deviceSecret (old stops)
OFFICE      block a phone / list phones / MAX_DEVICES limit
EVERY STEP  written to MOBILE_AUDIT
```

## 2. How the shared login is secured (the security model)

| # | Weakness of a shared login | Protection in this implementation |
|---|---|---|
| 1 | Anyone can read it from the APK | It opens only `/activate`, which also needs a valid one-time code (Program.cs 98-141). By itself it returns no data. |
| 2 | An attacker guesses activation codes | Code = 10 random characters from 32 = 50 bits (DeviceRepository 30-41); single use; expires; 5 wrong tries per phone+address lock 15 minutes; 50 per address; rate limit of 10 calls a minute per address (Program.cs 45-50). |
| 3 | Timing differences reveal which part was wrong | All three login parts are always compared, with a constant-time comparison (Program.cs 63-64, 116). Every failure returns the same message (114, 123). |
| 4 | One bad phone locks every customer out | Failures are counted per **phone + address**, never per the shared login (Program.cs 37-38, 110). |
| 5 | A stolen phone / leaked device secret | The office blocks the phone (`device-status`); the next `/renew` fails (Program.cs 164-168). Reset replaces the secret (170-171). |
| 6 | The APK key must change one day | `Gateway__AppApiKeyPrevious` keeps the old key working during the changeover (Program.cs 40, 116). |
| 7 | Someone abuses the admin calls | They need an admin key (24+ characters) **and** a call from an allowed address (180-185); without `Gateway__AdminKey` they do not exist (190, 203, 214). |
| 8 | A database leak exposes codes or secrets | Only SHA-256 hashes of the code and the device secret are stored (DeviceRepository 44, 47). Both are 50+ bit random values, so a plain hash is enough (no salt needed). |
| 9 | A code is burned by a phone that is refused | Code claim, limit check and phone registration are one transaction; a refused phone rolls it back (DeviceRepository 77-130). |
| 10 | No record of what happened | Every activation, renewal, reset, refusal and admin action is written to `MOBILE_AUDIT` (DeviceRepository 196-214). |

Still needed outside this code (see section 9): HTTPS, Play Integrity / App Attest in the app, secure storage on the phone, and a device-bound token check on API 2.

## 3. Settings (environment variables or `Start-API1-Gateway.cmd` / web.config)

| Setting | Meaning |
|---|---|
| `Gateway__ConnectionString` | Oracle login of API 1 (needs SELECT/INSERT/UPDATE on the new tables) |
| `Gateway__ConfigKey` | seals the access token; the same value on every API 2 |
| `Gateway__AppUser`, `Gateway__AppPassword`, `Gateway__AppApiKey` | the login built into the APK. All three must be set, or `/activate` answers 503 |
| `Gateway__AppApiKeyPrevious` | optional: the previous app key during a rotation |
| `Gateway__AdminKey` | 24+ characters; unset = admin calls do not exist |
| `Gateway__AdminAllowedIps` | comma separated addresses allowed to call admin; empty = only the server itself |
| `Gateway__MaxTokenHours` | longest life of an access token (default 24) |
| `Gateway__Api2Scheme` | `http` or `https`: the scheme put into API 2's address in the config |

## 4. Database script: `sql\11_device_activation.sql`

| Lines | Explanation |
|---|---|
| 1-8 | Comments: what the script does, why the tables exist, and that API 1's Oracle login needs rights on them. |
| 9 | `ALTER SESSION SET CURRENT_SCHEMA = CLASSICNEW` - every table below is created in the central schema. |
| 11-12 | Start of a PL/SQL block; `n` will hold "does this table exist" counts. |
| 13-18 | Helper `add_col(table, column, definition)`: counts the column in `user_tab_columns`; only if it is missing, runs `ALTER TABLE ... ADD`. This makes the script safe to run again. |
| 20 | Adds `MOBILE_CONTROL.MAX_DEVICES` (the most active phones one customer may have; NULL = no limit). |
| 22-25 | Creates `MOBILE_DEVICE` with only its key column `DEVICE_KEY` (primary key) if the table does not exist. |
| 26 | `DEVICE_ID` - the device id exactly as the phone sent it, for people to read. |
| 27 | `CTRL_ID` - the customer (row of MOBILE_CONTROL) this phone belongs to. |
| 28 | `USER_ID` - the ERP user the activation code was issued for (optional). |
| 29 | `SECRET_HASH` - SHA-256 of the phone's secret. The secret itself is never stored. |
| 30 | `STATUS` - `A` active, `B` blocked; default `A`. |
| 31 | `RESET_EPOCH` - raised on every reset / re-activation (for a later check on API 2). |
| 32-34 | When activated, when last renewed, the address of the first call. |
| 36-39 | Creates `MOBILE_ACTIVATION` with its key `ACT_ID` if missing. |
| 40 | `CODE_HASH` - SHA-256 of the code. The code itself is shown once to the office and not stored. |
| 41-42 | Which customer (and optionally which ERP user) the code is for. |
| 43-44 | `EXPIRES` and `USED_ON`: a code is valid only before EXPIRES and while USED_ON is empty. |
| 45-47 | Which phone used it, who created it, when. |
| 49-52 | Creates `MOBILE_AUDIT` with its key `AUD_ID` if missing. |
| 53-59 | Audit columns: time (default now), event name, customer, phone, address, result, detail. |
| 60-61 | End of the first block (`/` runs it). |
| 63-71 | Second block with helper `add_seq(name)`: creates a sequence only if missing. |
| 72-73 | Sequences for activation ids and audit ids. |
| 74-75 | Check constraint: `STATUS` can only be `A` or `B`. |
| 76-77 | **Unique** index on `CODE_HASH`: two codes can never have the same hash, and the code lookup is fast. |
| 78-81 | Indexes to list a customer's phones and to search the audit log by time. |
| 82-83 | End of the block. |

## 5. `src\Mobile.Common\DeviceRepository.cs`

### 5.1 Types (lines 1-28)

| Lines | Explanation |
|---|---|
| 1-3 | Cryptography (random numbers), Oracle driver, Oracle types (`OracleDate`). |
| 5 | Namespace shared with the rest of `Mobile.Common`. |
| 7-18 | `DeviceRow`: one `MOBILE_DEVICE` row as C# properties (key, id, customer, user, secret hash, active flag, epoch, dates). |
| 20 | Result states of an activation: `Ok`, `BadCode` (wrong / used / expired), `DeviceLimit` (customer is full). |
| 21 | `ActivateResult`: the state plus, when Ok, the customer, user and the new plain secret (returned once to the phone). |
| 23-25 | Comment and the class `DeviceRepository`. |
| 27-28 | Holds the connection string; a new connection is opened per call. |

### 5.2 Small helpers (lines 30-47)

| Lines | Explanation |
|---|---|
| 30 | The 32 characters a code may use. `0 O 1 I` are left out so a person cannot misread them. |
| 33 | `DeviceKey`: keeps only letters and digits, upper-case. "e10f 575b" and "E10F575B" become the same key, so spelling does not create a second phone. |
| 36-41 | `NewCode`: 10 characters, each chosen with `RandomNumberGenerator.GetInt32` (cryptographically secure, not `Random`); returned as `XXXXX-XXXXX`. 32^10 = 2^50 combinations. |
| 43 | `NormCode`: upper-cases and drops every character not in the alphabet, so the user may type lower case, spaces or the dash anywhere. |
| 44 | `CodeHash`: SHA-256 (hex) of the normalised code. |
| 46-47 | `NewSecret` makes a 32-byte random secret (URL-safe text); `SecretHash` is its SHA-256. |

### 5.3 `CreateActivation` (lines 49-67): the office issues a code

| Lines | Explanation |
|---|---|
| 50 | Inputs: customer, optional ERP user, hours of validity, who created it. Returns the code and its expiry time. |
| 52 | Generate the code in memory. |
| 53-56 | Open a connection and a command; `BindByName` makes `:name` parameters match by name, not by position. |
| 57-58 | Insert one row: the **hash** of the code, customer, user, `SYSDATE + hours/24` as expiry, creator, now. `RETURNING EXPIRES INTO :ex` hands back the expiry the database computed. |
| 59-63 | Bind the values as parameters (never joined into the SQL text, so no SQL injection). |
| 64-65 | The output parameter for the expiry, then execute. |
| 66 | Return the plain code (the only time it exists outside the person's hands) and the expiry. |

### 5.4 `Activate` (lines 69-130): the phone's first call, in one transaction

| Lines | Explanation |
|---|---|
| 71-74 | Inputs: code typed by the user, device id, caller address. Compute the code hash and the device key. |
| 75-77 | Open the connection and **begin a transaction**: nothing below is permanent until `Commit`. |
| 78-83 | Local helper `Cmd(sql)`: makes a command that belongs to this transaction. |
| 85-90 | **Claim the code**: one `UPDATE ... WHERE CODE_HASH = :h AND USED_ON IS NULL AND EXPIRES > SYSDATE`. Only one caller can ever change that row, so a code works once even if two phones send it at the same moment. If not exactly 1 row changed (wrong, used, expired) -> roll back, return `BadCode`. |
| 92-100 | Read which customer and ERP user the code belongs to. |
| 102-111 | **Limit check**: reads the customer's `MAX_DEVICES` and counts its other active phones. If a limit exists and the count has reached it, roll back (the code is **not** used up) and return `DeviceLimit`. A phone that is already registered is not counted against itself (`DEVICE_KEY <> :k`). |
| 113 | Create the phone's new random secret. |
| 114-118 | **MERGE**: if the phone is already known (re-install, new code) -> update it to this customer, store the new secret hash, set `A`, raise `RESET_EPOCH`; if new -> insert it. One statement, so two simultaneous activations of the same phone cannot create two rows. |
| 119-127 | Bind the parameters and run it. |
| 128 | `Commit`: the code is used and the phone registered together. |
| 129 | Return Ok with the plain secret (shown to the phone once; only its hash is stored). |

### 5.5 Reading and changing phones (lines 132-193)

| Lines | Explanation |
|---|---|
| 132 | The column list used by the two reads. |
| 134-140 | `MapDevice` turns one result row into a `DeviceRow`; empty database values become null / defaults. |
| 142-152 | `Find`: reads one phone by its device key. |
| 154-166 | `ListByCustomer`: all phones of one customer, newest first. |
| 168-181 | `Touch`: a renewal sets `LAST_RENEWED`; a reset (new secret given) also replaces `SECRET_HASH` and raises `RESET_EPOCH`, so the old secret stops working at once. |
| 183-193 | `SetStatus`: `A` or `B` for one phone. Returns true only if one row changed. |

### 5.6 `Audit` (lines 195-214)

Inserts one row in `MOBILE_AUDIT` (event, customer, phone key, address, result, detail cut to 200 characters). The whole body is in `try { } catch { }` (213): **a failing log must never stop a sign-in**. Nothing secret is logged: no code, no secret, no password.

### 5.7 `FailGate` (lines 217-231): the failure counter

| Lines | Explanation |
|---|---|
| 217-219 | Comment and class. It is kept in memory. |
| 221 | A thread-safe dictionary: key -> (number of failures, locked-until time). |
| 222-223 | Limits: by default 5 failures lock the key for 15 minutes. |
| 224 | `IsLocked`: the key is locked while its locked-until time is in the future. |
| 225-229 | `Fail`: first failure -> count 1. Later failures -> count + 1; if an earlier lock has already run out, counting starts again from 1 (227); when the count reaches the limit, set locked-until to now + 15 minutes (228). |
| 230 | `Clear`: a success removes the key. |

Note: it is per API 1 process. Restarting the service clears all locks; with two API 1 servers each keeps its own count.

## 6. `src\Mobile.Gateway\Program.cs`

### 6.1 Start-up and settings (lines 1-61)

| Lines | Explanation |
|---|---|
| 1-5 | Namespaces: crypto (constant-time compare), text, rate limiting, shared library. |
| 7-27 | Header comment: the flow, the five public calls, the admin calls and every setting. |
| 28-30 | Create the web application builder; run as a Windows service when started that way; `cfg` is the `Gateway` settings group. |
| 31 | Oracle connection string is **required**; a missing value stops start-up with a clear message. |
| 32 | `sealer`: encrypts and signs the access token with `ConfigKey`. |
| 33-34 | Token lifetime (0.25 h to 31 days, default 24 h) and the API 2 scheme (`https` only if set exactly so). |
| 35-36 | `repo` reads MOBILE_CONTROL; `devices` is the new `DeviceRepository`. |
| 37 | `gate`: failures per phone + address, 5 = locked 15 min. |
| 38 | `gateIp`: failures per address only, limit 50 (many phones can share one mobile-carrier address). |
| 39 | The shared login read from settings. Empty if missing. |
| 40 | The previous app key (rotation). |
| 41 | The admin key is accepted only if it is 24+ characters; otherwise `null`, which disables admin. |
| 42-43 | The allowed admin addresses, split on commas. |
| 45-50 | Rate limit policy `provision`: 10 calls per minute per caller address, answer 429 above that. |
| 51 | Do not send the server name header. |
| 52-54 | Swagger only when explicitly enabled. |
| 56-59 | Build the app, use Swagger and the rate limiter, get a logger. |
| 61 | `/health` answers `ok`. |
| 63-64 | `Same(a, b)`: hashes both with SHA-256 and compares with `FixedTimeEquals`. The time taken does not depend on how many characters match. Hashing first gives both sides equal length. |
| 65 | `Ip(c)`: the caller's address as text. |

### 6.2 `/gateway/v1/provision` (lines 67-96): old apps, unchanged behaviour

One login per company, checked against `MOBILE_CONTROL`. Lines 73-75 read and size-check the headers; 78-81 look the login up and verify password and key **both** (so timing does not reveal which was wrong); 82-86 refuse with one generic message; 88-93 enforce `PHONE_ID`; 94 logs; 95 returns the config. It now calls the shared `BuildAppConfig` instead of repeating the code.

### 6.3 `/gateway/v1/activate` (lines 98-141): the first call of a phone

| Lines | Explanation |
|---|---|
| 100-104 | Read the five headers: shared user, password, key, device id, activation code. |
| 105-106 | If the server has no shared login configured -> 503 (never open by accident). |
| 107-108 | Size and shape checks: a header missing, too long, a code over 40 characters, or a device id with fewer than 6 letters/digits -> 400. |
| 110 | `gk`: the key "device + address" for the failure counter; `ip` the address. |
| 111-112 | If this phone+address (5 failures) or this address (50 failures) is locked -> 429 without any further work. |
| 114 | The single message used for every login/code failure. |
| 116 | Check the shared login: the three comparisons are joined with `&` (not `&&`) so all three always run; the key may match the current **or** the previous key (rotation). |
| 117 | Only if the login is right does it try the code (`devices.Activate`, section 5.4). A wrong shared login never reaches the code table, so the app login cannot be used to test codes. |
| 118-124 | Wrong login/code: count a failure for the phone and for the address, audit it (the audit says "bad app login" or "bad code", but the caller only sees the generic text), log a warning, answer 401. |
| 125-130 | Customer full (`MAX_DEVICES`): audit, answer 409. The code stays unused. |
| 131-136 | Load the customer. If it is not active or its valid-until date has passed -> 403. |
| 137 | Success: clear the failure count of this phone. |
| 138-139 | Audit and log the activation. |
| 140 | Return the config with the new device secret. |
| 141 | Apply the rate limit. |

### 6.4 `/gateway/v1/renew` and `/reset` (lines 143-176)

| Lines | Explanation |
|---|---|
| 145 | One shared routine: `reset = false` renews, `true` also rotates the secret. |
| 147-150 | Read device id and device secret from the headers; size checks. |
| 151-152 | Failure key per phone + address; locked -> 429. |
| 154-155 | Find the phone; compare the SHA-256 of the received secret with the stored hash in constant time (`"-"` stands in when there is no hash, so the compare still runs). |
| 156-162 | Unknown phone or wrong secret: count a failure, audit, answer 401 with `reason: device-unknown`. The app must delete its file and show the activation screen. |
| 163-168 | Phone blocked, customer inactive, or valid-until passed -> 401 `blocked` (audited with the reason). |
| 169 | Success: clear the failure count. |
| 170-171 | For a reset create a new secret; `Touch` stores it (and the old one stops working), or only updates `LAST_RENEWED`. |
| 172-173 | Audit; return the config (with the new secret for a reset, otherwise none). |
| 175-176 | Register the two routes, both rate-limited. |

### 6.5 Admin calls (lines 178-218)

| Lines | Explanation |
|---|---|
| 180-185 | `IsAdmin`: the caller's address must be allowed (an address in `AdminAllowedIps`, or localhost when the list is empty) **and** the `x-admin-key` header must equal the admin key (constant-time). |
| 188-198 | `activation-code`: 404 if admin is off; 401 and an audit line if not allowed; the customer must exist and be active; hours limited to 1-168 (default 48); creates the code; audits; returns the code **once** with the customer name and expiry. |
| 201-209 | `device-status`: block (`active:false`) or re-enable one phone; audited; 404 for an unknown phone. |
| 212-218 | `devices?ctrlId=`: lists a customer's phones (id, user, active, epoch, dates). Never returns a secret or hash. |

### 6.6 `BuildAppConfig` (lines 220-276)

Shared by all four config-issuing calls. Lines 225-230 decide how long the access token lives (the **shortest** of the global maximum, the company's `TOKEN_MINUTES` and the end of its valid-until day) and when the app should renew (80 % of its life). Lines 232-236 seal the token (customer, mode, LOCA, unit, schema, dates). Lines 237-238 build API 2's address (from `Api2Scheme` and MOBILE_CONTROL) and API 1's own address. From line 240 the returned object is the file the phone saves: version 4, user name, empty `passwordEnc/apiKeyEnc` (the app must not store the password), the customer details, the API 1 paths (`activate`, `renew`, `reset`), `deviceSecret` (only filled when this response issues one), API 2's address, key and endpoints, and the auth block with the token.

### 6.7 End of the file (lines 278-281)

`app.Run()` starts the server. The two `record` lines define the JSON bodies of the admin calls.

## 7. Daily operation

1. **New customer phone:** office calls `admin/activation-code` for the customer -> gives the code to the user (SMS/WhatsApp/in person; valid 48 h) -> the user types it in the app.
2. **Phone lost / stolen:** office calls `admin/device-status` with `active:false`. The phone is cut off at its next renewal, and API 2 token life is at most 24 h.
3. **New phone replaces old:** block the old one (or raise `MAX_DEVICES`), issue a new code.
4. **Rotate the app key:** put the new key in `AppApiKey`, the old in `AppApiKeyPrevious`, ship the new APK, and remove `AppApiKeyPrevious` when old APKs are gone.
5. **Review:** `SELECT * FROM CLASSICNEW.MOBILE_AUDIT WHERE RESULT <> 'ok' ORDER BY AUD_ID DESC;` - many `refused` from one address = someone is guessing.

## 8. Test plan (to run before go-live)

1. Run `sql\11_device_activation.sql`; check the three tables exist.
2. Set `Gateway__AppUser/AppPassword/AppApiKey`, `Gateway__AdminKey`, then from the server: `admin/activation-code` -> a code.
3. `/activate` with the shared login + a device id + the code -> `success:true` with `deviceSecret`.
4. Repeat step 3 with the same code -> 401 (used). Wrong shared password -> 401, same text. Code of a 49-hour-old row -> 401.
5. `/renew` with device id + secret -> ok; with a wrong secret 5 times -> 429.
6. `/reset` -> new secret; the old secret now fails on `/renew`.
7. `admin/device-status` `active:false` -> `/renew` returns 401 `blocked`.
8. Set `MAX_DEVICES = 1`, activate a second phone -> 409 and the code stays usable.
9. Call an admin end point from another machine (not in `AdminAllowedIps`) -> 401.

## 9. Known limits and next steps (honest list)

* **No real-device proof.** The shared login can be copied; without Play Integrity / App Attest a script can try codes (limited by the lockouts above). Add this to `/activate` and `/renew`.
* **HTTPS is required** before real use. Codes, secrets and tokens must not cross the network in clear text. See the IIS steps given earlier (a domain name and a certificate are needed).
* **API 2 does not yet check `RESET_EPOCH` or bind the token to the device.** After a block or reset, an already issued access token works until it expires (24 h at most). Next step: put the device-key hash in the token and check it on API 2.
* **A code is used up even if the customer turns out to be inactive** (checked after activation, lines 131-136). The office just issues another code.
* **The failure counter is in memory** (reset by a restart, separate on each API 1 server). Use a table or a shared cache if API 1 runs on several servers.
* **MobileKeyManager has no screen for codes yet**; use the admin calls.
* **Behind a proxy the caller's address is the proxy's address.** Then configure forwarded headers before relying on per-address limits and `AdminAllowedIps`.
* The app team must keep `deviceSecret` in the Android Keystore / iOS Keychain (not in the config file), and call `/renew` when `refreshAfter` is reached.

---

## 10. Customer-end user check in API 2 (after API 1)

Added after section 9. Once API 1 has accepted the phone, API 2 asks the **customer's own database** two questions before it hands out its token:
**1. is this ERP user valid (USER_JAG)?  2. does this user have access to this company (USER_SCHEMA_LINK)?** Only if both answers are yes does the phone go ahead.
It is switched on per company with the master items `user-login` and `user-schema-link` (`ACTIVE = 'Y'`, script `sql\12_enable_user_gate.sql`); a company with them off behaves as before.

```
PHONE  -> API 1 (activate / renew)                  shared login + code / device secret  -> config
PHONE  -> API 2  POST /auth/token   x-api-key, x-signin-token, x-device-id, x-app-user=<ERP user>
           API 2 (customer's database):
             a. phone is in M_MACHINE                     (existing)           403 device-not-registered
             b. user is in USER_JAG (+ role filter)       user-login           403 user-not-allowed
             c. user has a row in USER_SCHEMA_LINK        user-schema-link     403 no-schema-access
           -> API 2 token with the checked user sealed in it
PHONE  -> API 2  every other call: the token already names the user (no second lookup)
PHONE  -> API 2  POST /auth/refresh  (about daily): a., b. and c. are repeated, so a removed user is cut off here
```

### 10.1 `src\Mobile.Common\UserGate.cs` (builds the two queries; no database access, so it is unit-tested)

| Lines | Explanation |
|---|---|
| 3-11 | Comment: the two checks, that a missing or inactive item skips its check, which columns come from which item setting, and the options. |
| 12-14 | Class `UserGate` and the two item names. |
| 16 | `Table`: `SCHEMA.TABLE` of an item (schema from the item's SCHEMA_SOURCE, e.g. CLASSICNEW). |
| 18-24 | `AddFilter`: if the item has a filter column and values (roles `CL,SU` or module `GP`), adds `UPPER(TRIM(col)) IN (UPPER(:f0), ...)`. Values are bind variables. |
| 27-35 | `BuildUserExists` (check b): validates the item's table and column names (`MasterQuery.Validate`, which also refuses credential-looking columns); the **first column** of `user-login` is the user column; query = `SELECT COUNT(*) ... WHERE UPPER(TRIM(user col)) = UPPER(:u)` plus the role filter. The user typed on the phone is only ever the bind `:u`, so it cannot change the SQL. |
| 38-58 | `BuildAccess` (check c): user column = option `UserColumn` (default `USER_ORA`), validated as an Oracle name (41-42); same user condition (44); module filter (45); lines 46-55 add the optional "allowed" condition: `AllowColumn` with `AllowValues` (for example `API_ALLOW` in `1`) as `TRIM(TO_CHAR(col)) IN (:a0, ...)`, and refuse a setup with a column but no values; line 56 adds `LOCA = :loca` (and `UNIT = :unit` in MVC) **from the company's own control row, never from the phone**, when the item has `UNIT_FILTER = Y`. |
| 57 | The finished `SELECT COUNT(*)`; the caller treats 0 as "not allowed". |

### 10.2 `src\Mobile.DataApi\UserGateApi.cs` (runs the queries)

| Lines | Explanation |
|---|---|
| 6-10 | Comment and class. |
| 12 | `Refuse`: the JSON answer `{success:false, reason, message}` with an HTTP status. |
| 15-23 | `Pick`: which user to check. On refresh the user sealed in the token is used (18-21); if the header names someone else, `403 user-mismatch` (19-20). On the first token call the header is used (22). |
| 26-31 | `Check`: if the company has no active `user-login` item with a column -> `(null, null)`, go ahead as before (28-29). Otherwise the user must be sent and at most 30 characters, else `400 user-required` (30-31). |
| 34-35 | Open the customer database with API 2's own login. |
| 37-41 | Check b. Count 0 -> log a warning and `403 user-not-allowed` (the text does not say whether the user exists elsewhere). |
| 43-50 | Check c, only if a `user-schema-link` item is active: count 0 -> `403 no-schema-access` with the company's LOCA / UNIT in the message. |
| 51 | Both passed: return the user. |
| 53-57 | Any database error -> `503 user-check-failed` (fail closed: an unreachable customer database never lets a phone in). |
| 60-67 | `Count`: runs one built query with bind variables and returns the number. |

### 10.3 Changes in existing files

| File and lines | Explanation |
|---|---|
| `Sealing.cs` 69-72 | `ClientConfig.AppUser`: the ERP user API 2 has checked. Sealed (encrypted and signed) in API 2's token; the phone cannot change it. Older tokens without it still open. |
| `Program.cs` (DataApi) 193-206 | `UserCheck`: picks the user (`Pick`), loads the company's items (cached 60 s) and runs `Check`; any error -> 503. |
| `Program.cs` 220-223 | `/auth/token`: after the machine check, run `UserCheck` with the header, put the checked user into the token (`config.AppUser`) and return `appUser` in the answer. |
| `Program.cs` 248-252 | `/auth/refresh`: `UserCheck` again with the user from the token, so a user removed since the last token is refused; the new token keeps `AppUser`. |
| `Program.cs` 130 | For every other call the token's user is stored in the request (`tokenUser`). |
| `Support.cs` 66-70 | `AppUser` (face, consent, attendance calls): when the token carries a checked user, it is used without a second database lookup, and a different `x-app-user` header is refused. |
| `ConfigValidator.cs` | When the office saves a `user-schema-link` row: `UserColumn` / `AllowColumn` must be valid Oracle names, and `AllowColumn` and `AllowValues` go together. |

### 10.4 What was tested on CLASSICDEV (control 5, BSP / DEWN; test rows removed afterwards)

| Case | Result |
|---|---|
| No `x-app-user` | 400 `user-required` |
| User not in USER_JAG | 403 `user-not-allowed` |
| Valid user, no link row for BSP | 403 `no-schema-access` |
| Valid user, link row has `API_ALLOW = 0` (allow value 1) | 403 `no-schema-access` |
| Valid user, link row `API_ALLOW = 1`, typed in lower case | 200, token issued, `appUser` returned |
| Call with that token | 200 |
| Refresh naming another user | 403 `user-mismatch` |
| Refresh with the same user | 200 |
| Link setting changed so the user no longer qualifies, then refresh | 403 `no-schema-access` (cut off at refresh) |
| `UNIT_FILTER = Y` (the BSP link rows have no UNIT) | 403 `no-schema-access` (scope enforced) |
| Both items switched off | 200, no header needed, `appUser: null` (as before) |

### 10.5 Limits and decisions for the office

* **The password is not checked.** `user-login` never reads a password column (credential-looking columns are refused by design). The check proves the user exists and has access, not that the person typing knows the password. If the ERP password must be verified, that needs its own call and agreed hashing; say so and it can be added.
* **Meaning of `API_ALLOW`.** In CLASSICDEV it holds 0, 1 and 35. Ask the office which values mean "may use the mobile app" and set `AllowValues` to those. Until set, any row for the user in the chosen module passes.
* **Module and scope.** The default filter is `MODULE_CODE = GP`; the test data for BSP uses module `BP`. Set the right module per customer. Turn `UNIT_FILTER` on only where link rows carry the company's LOCA / UNIT.
* **Cut-off time.** A user removed from USER_JAG or USER_SCHEMA_LINK is refused at the next refresh (`DataApi__TokenHours`, default 24 h), not instantly. Set a lower `TokenHours` for stricter control.
* **Cache.** Item settings are cached 60 seconds per token, so a changed setting takes up to a minute to apply.
* **Name case.** The returned `appUser` is the name as typed (`coreteam`), not the stored `USER_ORA` spelling.

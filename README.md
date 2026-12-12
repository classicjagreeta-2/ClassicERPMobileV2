# ClassicERPMobileV2

Database-driven replacement for `ClassicERPMobileAPI` (which read `masters.config.json`).

```
ACTIVATE     Classic staff activate the Phone ID in Classic Staff Master (MOBILE_CONTROL row: USER_ID blank, PHONE_ID = the phone)
             and register it at the client (USER_JAG.MOBILE_PHONE_ID, M_MACHINE)
FIRST TIME   Phone --> API 1  POST /gateway/v1/activate   x-api-key (APK key) + x-device-id (Phone ID)
                       <-- appConfig (version 5) + deviceSecret (given once)
LOGIN        Phone --> API 2  POST /mobile/v1/auth/login  x-api-key, x-signin-token, x-device-id + {userId, password}
                       <-- API 2 token; every other API 2 call sends Authorization: Bearer <token> (USER_JAG checked on every call)
EVERY ~90 D  Phone --> API 1  POST /gateway/v1/renew     x-device-id + x-device-secret  -> fresh appConfig
```

* **No database connection ever goes to the phone.** The tokens only say which company / mode / LOCA-UNIT / schema, phone and user, and until when;
  they are sealed so the phone cannot read or change them.
* **API 2 has no central database.** It holds the client's database login in its own settings (`DataApi__DbService`, `DataApi__DbUser`, `DataApi__DbPassword`).
* Removed 09-Dec-2026 (older app only): API 1 `/provision`, `/reset`, `/admin/activation-code`, `/admin/device-status`, `/admin/devices` and the
  version 4 appConfig (MOBILE_DEVICE / MOBILE_ACTIVATION phones); API 2 `/auth/token` (header `x-app-user`), `/auth/device-check` and
  `DataApi__AllowHeaderUser`. An API 2 token without a phone is refused (401 `login-required`).
* Full description: `docs\Mobile-Activation-API-Changes.docx`.
* **Mode**: `MOBILE_CONTROL.UNIT` blank = VB (no LOCA / unit / year filter); filled = MVC (`LOCA = :loca AND UNIT = :unit`, plus `DOC_YEAR` where flagged).
* **Master setup lives in each client's own database** (`MOBILE_MASTER_CONFIG`). The phone reads `GET /mobile/v1/plan` for the list, in order.

## Key (32+ characters, keep private)
| Setting | Where | What it does |
|---|---|---|
| `Gateway__ConfigKey` = `DataApi__ConfigKey` | API 1 and every API 2 | encrypts + signs the access token; **the phone never has it** |

`MOBILE_CONTROL` holds **no database login**: API 2 uses its own `DataApi__Db*` settings, and MobileKeyManager asks for the client's login
each time it opens a client database (not saved). `sql\08_drop_mobile_control_db_login.sql` drops the old `DB_USER`, `DB_PASSWORD_ENC`, `DB_HOST`
columns; `Gateway__DbPasswordKey` is no longer used.

## Setup
1. Central database: run `sql\01_mobile_control.sql` and `sql\02_mobile_master_config.sql`.
2. **Each client database**: the master setup table. Either run `sql\03_client_mobile_master_config.sql` connected as the client's login, or open
   *Master data setup…* in MobileKeyManager, choose the company, *Open its database* (type the client's database login), and answer *Yes* when it offers to create the table.
3. MobileKeyManager: *Add company…* and generate its API key / password.
4. API 1 environment: `Gateway__ConnectionString`, `Gateway__ConfigKey` (+ optional `Gateway__MaxTokenHours` default 24, `Gateway__Api2Scheme`, `Gateway__EnableSwagger`).
5. API 2 environment (each client server): `DataApi__ConfigKey`, `DataApi__DbService`, `DataApi__DbUser`, `DataApi__DbPassword`
   (+ optional `DataApi__DbHost` default localhost, `DataApi__DbPort` default 1521, `DataApi__EnableSwagger`).
6. API 1 also needs `Gateway__ApkKeys`; API 2 needs `DataApi__ApiKey` and `DataApi__PhoneIdKey` (see `publish\server64\Start-*.cmd.sample`).
7. Phone activation: `sql\14_phone_activation.sql` (central) and `sql\15_client_phone_login.sql` (each client), then Classic Staff Master.

## API 2 calls (all need `Authorization: Bearer <API 2 token from /auth/login>`)
| Call | Item (MOBILE_MASTER_CONFIG) |
|---|---|
| `GET /mobile/v1/plan` | the list of masters to read, in order |
| `GET /mobile/v1/masters/{key}` | READ items (masters, user-login, user-schema-link, unit) |
| `PUT /mobile/v1/masters/{key}/{id}` `{"value":"..."}` | the item's UPDATE column (employee face id) |
| `GET/POST/PUT /mobile/v1/face-recognition`, `GET/POST /mobile/v1/face-consent` | face-recognition, face-consent (OPTIONS: RequireConsent, EraseOnWithdrawn, MaxVectorLength) |
| `POST /mobile/v1/import-eye` | import-eye (OPTIONS: MaxRows, SkipDuplicates, ForceMcid, Sequence) |
| `POST /mobile/v1/upload/{key}` | other UPLOAD_INSERT items (never the three above) |

## What to know
* **The saved config is the key to the company's data until it expires.** There is no central check on later calls, so a company is cut off early only by
  changing that client's own database login or setup. Keep *valid-until* short (monthly) and keep `ConfigKey` private: anyone holding it can open or forge configs.
* A config made for one company cannot be changed (it is authenticated); a damaged, expired or foreign config is refused with 401.
* `launchSettings.json` files hold real keys and passwords after you fill them in: do not commit them.
* Swagger: `DataApi__EnableSwagger=true` / `Gateway__EnableSwagger=true` (off by default).

## Tested (CLASSICDEV)
First sign-in, then API 2 alone (API 1 stopped) serving the plan and masters from the client database with no database login of its own;
tampered / missing / old-style configs refused; master setup editing and table creation
in a client database; VB and MVC filters (MVC on `TMVC_*` test copies, `sql\test\`).
**Not tested:** a real MVC schema; a second server running API 2 on a different machine from the database; uploads that insert in MVC.

## The 64 server (103.234.116.64)
| Program | Port | Address |
|---|---|---|
| old Classic mobile API (unchanged) | 90 | http://103.234.116.64:90/ |
| **API 1** (Mobile.Gateway) | **93** | http://103.234.116.64:93/ - give this to the apps |
| **API 2** (Mobile.DataApi) | **94** | http://103.234.116.64:94/ - saved in MOBILE_CONTROL (IP_ADDRESS / HOSTED_PORT) for the companies on this server |

Copy publish\server64\ to the server and follow DEPLOY-64-SERVER.txt (Install-Services.cmd as administrator; opens 93 and 94).

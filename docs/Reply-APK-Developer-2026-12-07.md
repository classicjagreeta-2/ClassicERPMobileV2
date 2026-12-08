# Reply to the APK developer: points from the 5 December meeting

DRAFT. Items marked **[TO CONFIRM]** need a decision from the business before this is sent.

## 1. Moisture and net weight **[TO CONFIRM]**

- Moisture / Tare master (`GET /mobile/v1/masters/moisture`, table M_MOISTURE): use the row for the tea estate with the latest `EFF_DATE` on or before today.
- No row: moisture = 0 and net = gross - tare. **[TO CONFIRM]** Is the tare then 0 too, or is there a default?
- Formula: net = gross - moisture - tare, where moisture = gross x `MOISTURE_PER` / 100. Net is then rounded **down** to the `ROUND_OFF` step.
  Example: 3.680 - 0.037 - 0.200 = 3.443, rounded down to the step 1 = 3.000.
- **[TO CONFIRM]** How is the moisture amount rounded before it is taken off? Your example uses 0.04 (2 decimals). Our standard for weights is 3 decimals (0.037).
  The master also sends `PRECISION`, `NET_KG_ROFF` and `ROFF_TYPE`. Please confirm whether `PRECISION` sets the decimals of the moisture amount and `ROFF_TYPE` sets the rounding direction (down / nearest).
- **[TO CONFIRM]** What do `STD_DEDUCTION` and `BT_TOLERANCE` do in the formula, if anything?

## 2. Non-plucker and staff: job / Kamjari

Confirmed as you describe. Employee Name first. Job / Kamjari is filled in from the employee's `KMCD` (Employee master, `GET /mobile/v1/masters/employee`, column KMCD). If KMCD is blank, the supervisor picks the job from the Kamjari master (`GET /mobile/v1/masters/kamjari`). Pluckers stay as now.

## 3. Hazira Types in one day **[TO CONFIRM]**

Our understanding is the same: several Hazira Types per worker per day, in any order (for example C1 on a holiday without N1), but never the same type twice on one day.

How the server works today: import-eye checks that `hazira_code` is in the Hazira Type master. It treats a row as a repeat only when estate + hazira_code + date + employee + `app_record_id` are all the same, and then does not save it again. So the **app** must stop the same type twice in a day. Two rows with different `app_record_id` values are both saved.
**[TO CONFIRM]** whether the server should also refuse the same type twice in a day.

## 4. LOCA and UNIT in import-eye

**Do not send LOCA or UNIT.** import-eye does not accept them (a row that has them is refused as "unknown field"). API 2 fills them from the company the phone is activated for:
- **VB:** LOCA (when the import table has a LOCA column).
- **MVC:** LOCA and UNIT.

The phone cannot change them, so one phone always writes to its own company.

## 5. Time in / time out for staff **[TO CONFIRM: switch field]**

- import-eye fields: **`starttime`** (time in) and **`endtime`** (time out), format `HH:mm` (24-hour, for example `08:05`, `17:30`). Both are optional.
- The division field that switches this on is not in the Division master the app downloads today (M_DVSN: CODE, DESCN, TEA_ESTATE, PTYPE).
  **[TO CONFIRM]** Which M_DVSN column says "staff time in / out" and which value means on? Once we know, we add it to the Division master download.

## 6. Shift Master

- New key **`shift`**: `GET /mobile/v1/masters/shift` (also listed in `GET /mobile/v1/plan`). The old key with a space stops working.
- The 500 came from the master's setup in the client database. We are fixing it there.
- From this update, a master that fails gives the reason in the reply (for example `"error": "ORA-00942 (table not found, or no SELECT grant)"`). Please send us that text if it happens again.

-- CLASSICDEV only: test masters for CORETEAM (MOBILE_CONTROL CTRL_ID 5, MVC, LOCA BSP / UNIT DEWN, schema PAY_BOUGHTLEAF2027),
-- so the APK developer can try shift, tea-estate, hazira-type, moisture and the staff screens (their reply of 08-Dec-2026).
-- Found on 08-Dec-2026 (API 2 on port 94):
--   shift        500 ORA-00904: the item has DOC_YEAR_FILTER = 'Y' and M_SHIFT has no DOC_YEAR column; its only row is BSP / UNIT blank.
--   tea-estate   0 rows: M_TEA_ESTATE has no BSP row (the Dewan estates are under LOCA DEWAN / BURTOLL / LABAC / CENTRAL / BPKCH).
--   hazira-type  0 rows: M_HAZIRATYPE is empty.
--   moisture     not in the plan: the CTRL_ID 5 row is ACTIVE = 'N', and PAY_BOUGHTLEAF2027 has no M_MOISTURE table.
--   staff        the 154 BSP staff (PTYPE S, all with KMCD) have UNIT blank, so the MVC filter (UNIT = 'DEWN') leaves them out.
-- The values below are TEST values (copied from other CLASSICDEV schemas), not Dewan's real figures.
-- Keys: M_TEA_ESTATE / M_SHIFT / M_EMPL are keyed on LOCA + PTYPE + code (no UNIT), so BSP rows with UNIT blank are moved to DEWN
-- (UPDATE), not copied. ID columns are filled by the tables' insert triggers (*_BIR).

-- 1. Shift Master: no year filter (M_SHIFT has no DOC_YEAR), and send the shift times as well (for time in / time out).
UPDATE CLASSICNEW.MOBILE_MASTER_CONFIG
   SET DOC_YEAR_FILTER = 'N',
       COLUMN_LIST = 'PK_SHIFT_CODE,DESCRIPTION,SHIFT_START_FROM,SHIFT_END_AT,SHIFT_GRACE_PERIOD,PTYPE,SCHEMA_TYPE'
 WHERE ITEM_KEY = 'shift' AND APP_MODE = 'MVC';
--   The shift row itself (BSP / UNIT blank) can only be moved to DEWN with an UPDATE (key LOCA + PTYPE + PK_SHIFT_CODE). On 08-Dec-2026
--   that failed: history trigger BFRUPDDEL_M_SHIFT (12-Aug-2026) still uses the old column names (:OLD.CODE, :OLD.TOT_HRS ...), which
--   M_SHIFT lost when it was changed on 30-Sep-2026, so it is INVALID and any UPDATE / DELETE on M_SHIFT fails.
--   Fixed by 10_fix_m_shift_history_trigger.sql; this was then run on 08-Dec-2026:
-- UPDATE PAY_BOUGHTLEAF2027.M_SHIFT SET UNIT = 'DEWN' WHERE LOCA = 'BSP' AND UNIT IS NULL;

-- 2. Tea Estate Master: the estates the BSP / DEWN divisions point to (M_DVSN.TEA_ESTATE = B1, B2, C1, D1, L1).
INSERT INTO PAY_BOUGHTLEAF2027.M_TEA_ESTATE (ID, LOCA, UNIT, GLOCA, CODE, DESCN, PTYPE, SCHEMA_TYPE, U_NAME, U_ENTDT, O_USER, T_ID)
SELECT 0, 'BSP', 'DEWN', e.GLOCA, e.CODE, MAX(e.DESCN), e.PTYPE, e.SCHEMA_TYPE, 'CORETEAM', SYSDATE, 'MOBILE', 'MOBILE'
  FROM PAY_BOUGHTLEAF2027.M_TEA_ESTATE e
 WHERE e.CODE IN (SELECT DISTINCT TEA_ESTATE FROM PAY_BOUGHTLEAF2027.M_DVSN WHERE LOCA = 'BSP' AND UNIT = 'DEWN')
   AND e.LOCA IN ('BURTOLL', 'BPKCH', 'CENTRAL', 'DEWAN', 'LABAC')
   AND NOT EXISTS (SELECT 1 FROM PAY_BOUGHTLEAF2027.M_TEA_ESTATE x WHERE x.LOCA = 'BSP' AND x.PTYPE = e.PTYPE AND x.CODE = e.CODE)
 GROUP BY e.GLOCA, e.CODE, e.PTYPE, e.SCHEMA_TYPE;
-- C1 and B2 exist only for workers (W); add the staff (S) copy so both screens find them
INSERT INTO PAY_BOUGHTLEAF2027.M_TEA_ESTATE (ID, LOCA, UNIT, GLOCA, CODE, DESCN, PTYPE, SCHEMA_TYPE, U_NAME, U_ENTDT, O_USER, T_ID)
SELECT 0, LOCA, UNIT, GLOCA, CODE, DESCN, 'S', SCHEMA_TYPE, 'CORETEAM', SYSDATE, 'MOBILE', 'MOBILE'
  FROM PAY_BOUGHTLEAF2027.M_TEA_ESTATE w
 WHERE w.LOCA = 'BSP' AND w.PTYPE = 'W'
   AND NOT EXISTS (SELECT 1 FROM PAY_BOUGHTLEAF2027.M_TEA_ESTATE x WHERE x.LOCA = 'BSP' AND x.PTYPE = 'S' AND x.CODE = w.CODE);

-- 3. Hazira Type: the three types IMPORT_EYE already uses (N1 normal, C1 extra, O1 overtime), as in PAY_BBTE_NOR2027.
INSERT INTO PAY_BOUGHTLEAF2027.M_HAZIRATYPE (ID, LOCA, UNIT, GLOCA, CODE, DESCN, PTYPE, SCHEMA_TYPE, U_NAME, U_ENTDT, O_USER, T_ID)
SELECT 0, 'BSP', 'DEWN', 'G00007', h.CODE, h.DESCN, p.PTYPE, 'N1', 'CORETEAM', SYSDATE, 'MOBILE', 'MOBILE'
  FROM PAY_BBTE_NOR2027.M_HAZIRATYPE h CROSS JOIN (SELECT 'W' PTYPE FROM DUAL UNION ALL SELECT 'S' FROM DUAL) p
 WHERE h.PTYPE = 'W' AND h.LOCA = 'BTE'
   AND NOT EXISTS (SELECT 1 FROM PAY_BOUGHTLEAF2027.M_HAZIRATYPE x WHERE x.LOCA = 'BSP' AND x.UNIT = 'DEWN' AND x.CODE = h.CODE AND x.PTYPE = p.PTYPE);

-- 4. Moisture / Tare: the table (same layout as PAY_BPTE_NOR2027.M_MOISTURE), one test row per estate, and the item switched on.
CREATE TABLE PAY_BOUGHTLEAF2027.M_MOISTURE AS SELECT * FROM PAY_BPTE_NOR2027.M_MOISTURE WHERE 1 = 0;
--   API 2 reads it with its own login (DataApi__DbUser on the 64 server); if that is not PAY_BOUGHTLEAF2027 itself:
--   GRANT SELECT ON PAY_BOUGHTLEAF2027.M_MOISTURE TO <API 2 login>;
INSERT INTO PAY_BOUGHTLEAF2027.M_MOISTURE (AUTOID, LOCA, UNIT, GLOCA, TEA_ESTATE, EFF_DATE, MOISTURE_PER, STD_DEDUCTION, TARE_WEIGHT,
       PRECISION, ROUND_OFF, NET_KG_ROFF, ROFF_TYPE, PROD_DEVICE, ATTN_FACE, SHOW_ACT_WEIGHT, PTYPE, SCHEMA_TYPE, U_NAME, U_ENTDT, O_USER, T_ID)
SELECT ROWNUM, 'BSP', 'DEWN', 'G00007', CODE, DATE '2026-04-01', 1, 0.2, 0.2, 1, 0.5, 0.5, 'N', 'N', 'N', 'N', 'W', 'N1', 'CORETEAM', SYSDATE, 'MOBILE', 'MOBILE'
  FROM (SELECT DISTINCT CODE FROM PAY_BOUGHTLEAF2027.M_TEA_ESTATE WHERE LOCA = 'BSP' AND UNIT = 'DEWN' AND PTYPE = 'W') e
 WHERE NOT EXISTS (SELECT 1 FROM PAY_BOUGHTLEAF2027.M_MOISTURE m   -- safe to run again: no second copy
                    WHERE m.LOCA = 'BSP' AND m.UNIT = 'DEWN' AND m.TEA_ESTATE = e.CODE AND m.EFF_DATE = DATE '2026-04-01');
UPDATE CLASSICNEW.MOBILE_MASTER_CONFIG SET ACTIVE = 'Y' WHERE ITEM_KEY = 'moisture' AND CTRL_ID = 5;

-- 5. Staff: move the BSP staff to UNIT DEWN (the only BSP unit with mobile access). Every one of them has a KMCD.
UPDATE PAY_BOUGHTLEAF2027.M_EMPL SET UNIT = 'DEWN' WHERE LOCA = 'BSP' AND UNIT IS NULL AND PTYPE = 'S';

-- 6. Employee size: 100 002 rows in division AN01 (and 2 354 in B201 with only 3 names) were bulk test rows added by CORETEAM
--    between 22-Sep and 04-Nov-2026. Switching them off leaves the real Dewan workers (D101-D104, about 4 000) plus the staff.
--    Left commented: run only once it is agreed that the paging test no longer needs them.
-- UPDATE PAY_BOUGHTLEAF2027.M_EMPL SET ACTIVE_TAG = 'N' WHERE LOCA = 'BSP' AND UNIT = 'DEWN' AND DVSN_CODE = 'AN01' AND U_NAME = 'CORETEAM';

COMMIT;

-- check (API 2 caches a company's setup for a minute):
--   GET /mobile/v1/masters/shift, tea-estate, hazira-type, moisture -> rows;  GET /mobile/v1/plan lists moisture (seq 140)
SELECT 'tea-estate' M, COUNT(*) N FROM PAY_BOUGHTLEAF2027.M_TEA_ESTATE WHERE LOCA = 'BSP' AND UNIT = 'DEWN'
UNION ALL SELECT 'hazira-type', COUNT(*) FROM PAY_BOUGHTLEAF2027.M_HAZIRATYPE WHERE LOCA = 'BSP' AND UNIT = 'DEWN'
UNION ALL SELECT 'shift', COUNT(*) FROM PAY_BOUGHTLEAF2027.M_SHIFT WHERE LOCA = 'BSP' AND UNIT = 'DEWN'
UNION ALL SELECT 'moisture', COUNT(*) FROM PAY_BOUGHTLEAF2027.M_MOISTURE WHERE LOCA = 'BSP' AND UNIT = 'DEWN'
UNION ALL SELECT 'staff', COUNT(*) FROM PAY_BOUGHTLEAF2027.M_EMPL WHERE LOCA = 'BSP' AND UNIT = 'DEWN' AND PTYPE = 'S' AND ACTIVE_TAG = 'Y';

-- undo:
--   UPDATE CLASSICNEW.MOBILE_MASTER_CONFIG SET DOC_YEAR_FILTER = 'Y', COLUMN_LIST = 'PK_SHIFT_CODE,DESCRIPTION,PTYPE,SCHEMA_TYPE' WHERE ITEM_KEY = 'shift' AND APP_MODE = 'MVC';
--   UPDATE CLASSICNEW.MOBILE_MASTER_CONFIG SET ACTIVE = 'N' WHERE ITEM_KEY = 'moisture' AND CTRL_ID = 5;
--   UPDATE PAY_BOUGHTLEAF2027.M_SHIFT SET UNIT = NULL WHERE LOCA = 'BSP' AND UNIT = 'DEWN';
--   UPDATE PAY_BOUGHTLEAF2027.M_EMPL SET UNIT = NULL WHERE LOCA = 'BSP' AND UNIT = 'DEWN' AND PTYPE = 'S';
--   DELETE FROM PAY_BOUGHTLEAF2027.M_TEA_ESTATE WHERE LOCA = 'BSP' AND UNIT = 'DEWN' AND U_NAME = 'CORETEAM' AND O_USER = 'MOBILE';
--   DELETE FROM PAY_BOUGHTLEAF2027.M_HAZIRATYPE WHERE LOCA = 'BSP' AND UNIT = 'DEWN' AND O_USER = 'MOBILE';
--   DROP TABLE PAY_BOUGHTLEAF2027.M_MOISTURE;
--   COMMIT;

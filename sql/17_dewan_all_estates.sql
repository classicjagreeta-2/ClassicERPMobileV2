-- Dewan (VB, MAIN_UNIT = DEWA): one phone gets the data of the WHOLE main unit, every LOCA of PAY_DEWAN_NOR2027 (DEWAN, LABAC, BURTOLL and
-- any other LOCA its masters use, e.g. CENTRAL / BPKCH). Division = 42. Decided 15-Dec-2026.
-- 16_vb_wages_control.sql finds the schema through MAIN_UNIT; this script then opens all LOCAs of that schema.
-- Run step by step, AFTER the API 2 that knows the option Locas is deployed. Safe to run again (e.g. when a new LOCA is added): the list is
-- read from the masters and replaces the earlier one. The option counts only for a phone whose own LOCA is in the list.
-- If the tables of next year are in a new schema, change PAY_DEWAN_NOR2027 below.

-- 1. CHECK FIRST (changes nothing)
-- 1a. the main unit and its schema: expect MAIN_UNIT = DEWA, SCHEMA_COMMON = PAY_DEWAN_NOR2027
SELECT DISTINCT USR_ID, MAIN_UNIT, SCHEMA_COMMON FROM CLASSICNEW.WAGES_CONTROL WHERE UPPER(TRIM(USR_ID)) = 'PAY_DEWAN_NOR2027';
-- 1b. the LOCAs the phone will get, with the number of divisions, tea estates and employees of each
SELECT LOCA, SUM(D) DIVISIONS, SUM(T) TEA_ESTATES, SUM(E) EMPLOYEES FROM (
  SELECT TRIM(LOCA) LOCA, 1 D, 0 T, 0 E FROM PAY_DEWAN_NOR2027.M_DVSN UNION ALL
  SELECT TRIM(LOCA), 0, 1, 0 FROM PAY_DEWAN_NOR2027.M_TEA_ESTATE UNION ALL
  SELECT TRIM(LOCA), 0, 0, 1 FROM PAY_DEWAN_NOR2027.M_EMPL WHERE UPPER(TRIM(ACTIVE_TAG)) = 'Y')
 GROUP BY LOCA ORDER BY LOCA;
-- 1c. must return no rows: a division code + type in two LOCAs (attendance for it would be refused)
SELECT TRIM(CODE) CODE, PTYPE, COUNT(DISTINCT LOCA) ESTATES FROM PAY_DEWAN_NOR2027.M_DVSN
 GROUP BY TRIM(CODE), PTYPE HAVING COUNT(DISTINCT LOCA) > 1;
-- 1d. must return no rows: an employee code in two LOCAs (face enrolment / consent for it would be refused)
SELECT EMPCD, COUNT(DISTINCT LOCA) ESTATES FROM PAY_DEWAN_NOR2027.M_EMPL GROUP BY EMPCD HAVING COUNT(DISTINCT LOCA) > 1;

-- 2. The setting. Expected: 9 rows updated. Otherwise ROLLBACK: an item is missing or its UNIT_FILTER is not Y.
UPDATE CLASSICNEW.MOBILE_MASTER_CONFIG
   SET OPTIONS = LTRIM(LTRIM(REGEXP_REPLACE(OPTIONS, ';?Locas=[^;]*', ''), ';') || ';Locas=' ||
                 (SELECT LISTAGG(LOCA, ',') WITHIN GROUP (ORDER BY LOCA) FROM (
                    SELECT TRIM(LOCA) LOCA FROM PAY_DEWAN_NOR2027.M_DVSN       WHERE TRIM(LOCA) IS NOT NULL UNION
                    SELECT TRIM(LOCA)      FROM PAY_DEWAN_NOR2027.M_TEA_ESTATE WHERE TRIM(LOCA) IS NOT NULL UNION
                    SELECT TRIM(LOCA)      FROM PAY_DEWAN_NOR2027.M_DEK        WHERE TRIM(LOCA) IS NOT NULL UNION
                    SELECT TRIM(LOCA)      FROM PAY_DEWAN_NOR2027.M_SECT       WHERE TRIM(LOCA) IS NOT NULL UNION
                    SELECT TRIM(LOCA)      FROM PAY_DEWAN_NOR2027.M_EMPL       WHERE TRIM(LOCA) IS NOT NULL)), ';')
 WHERE APP_MODE = 'VB' AND CTRL_ID IS NULL AND UNIT_FILTER = 'Y'
   AND ITEM_KEY IN ('tea-estate', 'division', 'dek', 'section', 'employee', 'moisture', 'face-consent', 'face-recognition', 'import-eye');

-- 3. Look at the result: all 9 items must have Locas=... with DEWAN, LABAC and BURTOLL in it
SELECT CTRL_ID, ITEM_KEY, ACTIVE, UNIT_FILTER, OPTIONS FROM CLASSICNEW.MOBILE_MASTER_CONFIG
 WHERE APP_MODE = 'VB'
   AND ITEM_KEY IN ('tea-estate', 'division', 'dek', 'section', 'employee', 'moisture', 'face-consent', 'face-recognition', 'import-eye')
 ORDER BY ITEM_KEY, CTRL_ID;

-- 4. Then type COMMIT; yourself. API 2 uses it within a minute; the phone must download its masters again.
-- Undo (back to the phone's own LOCA only):
-- UPDATE CLASSICNEW.MOBILE_MASTER_CONFIG SET OPTIONS = LTRIM(REGEXP_REPLACE(OPTIONS, ';?Locas=[^;]*', ''), ';') WHERE OPTIONS LIKE '%Locas=%';
-- COMMIT;

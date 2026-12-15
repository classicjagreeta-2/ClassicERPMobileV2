-- VB companies: masters are found through WAGES_CONTROL, the way the VB ERP does it (decided 15-Dec-2026).
--   MOBILE_CONTROL.SCHEMA_NAME -> WAGES_CONTROL row of that schema -> SCHEMA_COMMON;
--   a master listed in MASTER_TABLE_LOCATION for the MAIN_UNIT is read from SCHEMA_COMMON, every other one from the company's own schema.
--   MAIN_UNIT = MOBILE_CONTROL.MAIN_UNIT, else the one in WAGES_CONTROL. Nothing found = the company's own schema (API 2 logs why).
-- Nothing is fixed in API 2: all names below are settings (MOBILE_MASTER_CONFIG, item 'control'). Without them API 2 reads the own schema only.
-- Run on EACH client database, after the API 2 that knows these options is deployed (if MOBILE_MASTER_CONFIG is in API 2's own login schema:
-- connect as that login, leave out the ALTER SESSION). API 2's login needs SELECT on both tables and on the masters of the common schema.
-- It applies to every VB company of this database.
ALTER SESSION SET CURRENT_SCHEMA = CLASSICNEW;

-- 1. LOOK FIRST. 1a. the columns: USR_ID and SCHEMA_COMMON must be there (MAIN_UNIT is optional), and MAIN_UNIT and TBNAME in the list table
SELECT OWNER, TABLE_NAME, COLUMN_NAME FROM ALL_TAB_COLUMNS
 WHERE TABLE_NAME IN ('WAGES_CONTROL', 'MASTER_TABLE_LOCATION') AND COLUMN_NAME IN ('USR_ID', 'SCHEMA_COMMON', 'MAIN_UNIT', 'TBNAME')
 ORDER BY 1, 2, 3;
-- 1b. the VB phones and the common schema each would use (more than one line per phone = several control rows)
SELECT DISTINCT p.CTRL_ID, p.CLIENT_NAME_DISPLAY, p.LOCA, p.MAIN_UNIT, p.SCHEMA_NAME, w.USR_ID, w.SCHEMA_COMMON
  FROM MOBILE_CONTROL p LEFT JOIN WAGES_CONTROL w ON UPPER(TRIM(w.USR_ID)) = UPPER(TRIM(p.SCHEMA_NAME))
 WHERE TRIM(p.UNIT) IS NULL ORDER BY p.CTRL_ID;

-- 2. The setting. Expected: 1 row updated.
UPDATE MOBILE_MASTER_CONFIG
   SET OPTIONS = 'CompanyColumn=USR_ID;CommonColumn=SCHEMA_COMMON;' ||
                 (SELECT CASE WHEN COUNT(*) > 0 THEN 'MainUnitColumn=MAIN_UNIT;' END FROM ALL_TAB_COLUMNS
                   WHERE OWNER = 'CLASSICNEW' AND TABLE_NAME = 'WAGES_CONTROL' AND COLUMN_NAME = 'MAIN_UNIT') ||
                 'ListTable=MASTER_TABLE_LOCATION;ListUnitColumn=MAIN_UNIT;ListTableColumn=TBNAME'
 WHERE APP_MODE = 'VB' AND ITEM_KEY = 'control' AND CTRL_ID IS NULL AND ACTIVE = 'Y';

-- 3. Every master of the company schema is looked up in the list, also Hazira Type, Leaf Type and Moisture (as in the ERP).
UPDATE MOBILE_MASTER_CONFIG SET REQUIRE_LISTING = 'Y'
 WHERE APP_MODE = 'VB' AND OP_TYPE = 'READ' AND TRIM(SCHEMA_SOURCE) IS NULL AND REQUIRE_LISTING <> 'Y';

-- 4. Check, then type COMMIT; (or ROLLBACK;) yourself. API 2 uses it within a minute; the phones download their masters again.
SELECT CTRL_ID, ITEM_KEY, OP_TYPE, SCHEMA_SOURCE, TABLE_NAME, UNIT_FILTER, REQUIRE_LISTING, ACTIVE, OPTIONS
  FROM MOBILE_MASTER_CONFIG WHERE APP_MODE = 'VB' ORDER BY SEQ_NO;

-- Undo (run BOTH before going back to an older API 2: it refuses a master that has REQUIRE_LISTING = Y and is not listed):
-- UPDATE MOBILE_MASTER_CONFIG SET OPTIONS = NULL WHERE APP_MODE = 'VB' AND ITEM_KEY = 'control' AND CTRL_ID IS NULL;
-- UPDATE MOBILE_MASTER_CONFIG SET REQUIRE_LISTING = 'N' WHERE APP_MODE = 'VB' AND ITEM_KEY IN ('hazira-type', 'leaf-type', 'moisture');
-- COMMIT;

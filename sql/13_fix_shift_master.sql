-- Shift Master: give it a key without spaces ('shift'), then find why GET /mobile/v1/masters/<key> answers 500.
-- Run in the CUSTOMER's database where its MOBILE_MASTER_CONFIG lives (connected as the login API 2 uses, DataApi__DbUser).
-- The phone reads it at GET /mobile/v1/masters/shift once this is done (the plan, GET /mobile/v1/plan, gives the new path within a minute).
-- MobileKeyManager refuses keys with spaces, so the row was entered with SQL; it can also be fixed there (Master data setup -> the row -> Key).

-- 1. rows whose key is not lowercase letters / digits / '-' (the rule MobileKeyManager applies); expect the Shift Master row here
SELECT CFG_ID, CTRL_ID, APP_MODE, SEQ_NO, '[' || ITEM_KEY || ']' AS ITEM_KEY, OP_TYPE, SCHEMA_SOURCE, TABLE_NAME, COLUMN_LIST, ALIASES,
       FILTER_COLUMN, FILTER_VALUES, UNIT_FILTER, DOC_YEAR_FILTER, REQUIRE_LISTING, ACTIVE
  FROM MOBILE_MASTER_CONFIG
 WHERE NOT REGEXP_LIKE(ITEM_KEY, '^[a-z0-9-]{1,40}$');

-- 2. rename it to 'shift' (every mode / company row of it). Check step 1 first: this matches any key that contains "shift".
UPDATE MOBILE_MASTER_CONFIG SET ITEM_KEY = 'shift'
 WHERE LOWER(ITEM_KEY) LIKE '%shift%' AND ITEM_KEY <> 'shift';
COMMIT;

-- 3. why it answers 500: the table must exist for the schema API 2 reads (SCHEMA_SOURCE, blank = the company's schema in MOBILE_CONTROL)
--    and every column in COLUMN_LIST must be in it. Replace <SCHEMA> with that schema and <TABLE> with TABLE_NAME from step 1.
-- SELECT COLUMN_NAME FROM ALL_TAB_COLUMNS WHERE OWNER = '<SCHEMA>' AND TABLE_NAME = '<TABLE>' ORDER BY COLUMN_ID;
--    no rows             -> wrong table name, or API 2's login has no SELECT grant on it:  GRANT SELECT ON <SCHEMA>.<TABLE> TO <API 2 login>;
--    a column is missing -> correct COLUMN_LIST (and ALIASES / FILTER_COLUMN).
--    UNIT_FILTER = 'Y' in MVC -> the table needs LOCA and UNIT columns (and DOC_YEAR when DOC_YEAR_FILTER = 'Y'); otherwise set UNIT_FILTER = 'N'.
-- After the API 2 update of 07-Dec-2026 the 500 reply itself names the cause (e.g. "ORA-00942 (table not found, or no SELECT grant)").

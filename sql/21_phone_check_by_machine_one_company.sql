-- One ERP user on more than one phone, for ONE company only (sql\20 does it for every company of the database).
-- Run on the CLIENT database, connected as CLASSICNEW, with Run Script (F5). Idempotent: safe to run again.
-- For each phone row of the company in MOBILE_CONTROL it gives that row its own 'user-login' setting (a copy of the default) with
-- PhoneCheck=Machine: the phone must be on a machine in M_MACHINE, and any ERP user with the role and unit access can log in on it.
-- Other companies keep one phone per user.
-- The setting is per phone row: after adding a new phone for this company, run the script again.
-- Needs API 2 of 15-Dec-2026 or later. API 2 picks the change up within a minute.
SET SERVEROUTPUT ON
ALTER SESSION SET CURRENT_SCHEMA = CLASSICNEW;

DECLARE
  c_company CONSTANT VARCHAR2(100) := 'Bengal Tea';   -- the Company name shown in Classic Staff Master
  phones NUMBER := 0;
  n      NUMBER;
BEGIN
  FOR p IN (SELECT CTRL_ID, CASE WHEN TRIM(UNIT) IS NULL THEN 'VB' ELSE 'MVC' END AS MD FROM MOBILE_CONTROL
             WHERE UPPER(TRIM(CLIENT_NAME_DISPLAY)) = UPPER(c_company) AND TRIM(PHONE_ID) IS NOT NULL) LOOP
    -- without the machine check nothing would check the phone, and API 2 would refuse every login
    SELECT COUNT(*) INTO n FROM MOBILE_MASTER_CONFIG
     WHERE ITEM_KEY = 'machine' AND APP_MODE = p.MD AND OP_TYPE = 'CONTROL' AND ACTIVE = 'Y' AND (CTRL_ID IS NULL OR CTRL_ID = p.CTRL_ID);
    IF n = 0 THEN
      RAISE_APPLICATION_ERROR(-20004, 'The machine check is off for phone row ' || p.CTRL_ID || ': run sql\07_machine_check.sql first. Nothing was changed.');
    END IF;

    INSERT INTO MOBILE_MASTER_CONFIG (CFG_ID, CTRL_ID, APP_MODE, SEQ_NO, ITEM_KEY, DESCRIPTION, OP_TYPE, SCHEMA_SOURCE, TABLE_NAME, COLUMN_LIST, ALIASES,
           FILTER_COLUMN, FILTER_VALUES, UNIT_FILTER, REQUIRE_LISTING, ALLOW_CLIENTS, UPDATE_KEY_COL, UPDATE_COL, UPDATE_MAXLEN, ACTIVE, REMARKS, OPTIONS, DOC_YEAR_FILTER)
    SELECT SEQ_MOBILE_MASTER_CONFIG.NEXTVAL, p.CTRL_ID, APP_MODE, SEQ_NO, ITEM_KEY, DESCRIPTION, OP_TYPE, SCHEMA_SOURCE, TABLE_NAME, COLUMN_LIST, ALIASES,
           FILTER_COLUMN, FILTER_VALUES, UNIT_FILTER, REQUIRE_LISTING, ALLOW_CLIENTS, UPDATE_KEY_COL, UPDATE_COL, UPDATE_MAXLEN, ACTIVE, REMARKS, OPTIONS, DOC_YEAR_FILTER
      FROM MOBILE_MASTER_CONFIG d
     WHERE d.CTRL_ID IS NULL AND d.APP_MODE = p.MD AND d.ITEM_KEY = 'user-login'
       AND NOT EXISTS (SELECT 1 FROM MOBILE_MASTER_CONFIG o WHERE o.CTRL_ID = p.CTRL_ID AND o.APP_MODE = p.MD AND o.ITEM_KEY = 'user-login');

    UPDATE MOBILE_MASTER_CONFIG
       SET OPTIONS = CASE WHEN OPTIONS IS NULL THEN 'PhoneColumn=PHONE_ID;PhoneFormat=Hmac' ELSE OPTIONS END || ';PhoneCheck=Machine'
     WHERE CTRL_ID = p.CTRL_ID AND APP_MODE = p.MD AND ITEM_KEY = 'user-login' AND (OPTIONS IS NULL OR OPTIONS NOT LIKE '%PhoneCheck=%');
    phones := phones + 1;
  END LOOP;

  IF phones = 0 THEN
    RAISE_APPLICATION_ERROR(-20005, 'No phone row in MOBILE_CONTROL has the company name ' || c_company || '. Nothing was changed.');
  END IF;
  COMMIT;
  DBMS_OUTPUT.PUT_LINE(phones || ' phone row(s) of ' || c_company || ' use PhoneCheck=Machine.');
END;
/

-- check: only this company's CTRL_ID rows show PhoneCheck=Machine; the rows with an empty CTRL_ID must not
SELECT CTRL_ID, APP_MODE, ACTIVE, OPTIONS FROM MOBILE_MASTER_CONFIG WHERE ITEM_KEY = 'user-login' ORDER BY APP_MODE, CTRL_ID;

-- Back to one phone per user for this company:
--   UPDATE MOBILE_MASTER_CONFIG SET OPTIONS = REPLACE(OPTIONS, ';PhoneCheck=Machine', '')
--    WHERE ITEM_KEY = 'user-login' AND CTRL_ID IN (SELECT CTRL_ID FROM MOBILE_CONTROL WHERE UPPER(TRIM(CLIENT_NAME_DISPLAY)) = 'BENGAL TEA');
--   COMMIT;

-- NO phone check at the client: any ERP user can log in on any phone API 1 has activated (agreed 22-Dec-2026).
-- Run on the CLIENT database, connected as CLASSICNEW, with Run Script (F5). Idempotent: safe to run again.
-- For ONE company (the Company name shown in Classic Staff Master), for every phone row of it in MOBILE_CONTROL:
--   * its own 'user-login' setting with PhoneCheck=None: USER_JAG.PHONE_ID is not looked at, so a user is not tied to a phone and a phone is
--     not tied to a user; the user, role, password and USER_SCHEMA_LINK units are still checked at login and on every API 2 call;
--   * the 'machine' item switched off for those phone rows (M_MACHINE is not looked at either).
-- The only phone control left is the activation in API 1 (the phone's MOBILE_CONTROL row: active, valid dates, key collected).
-- Needs API 2 of 22-Dec-2026 or later. API 2 picks the change up within a minute. Run it again after adding a new phone for this company.
SET SERVEROUTPUT ON
ALTER SESSION SET CURRENT_SCHEMA = CLASSICNEW;

DECLARE
  c_company CONSTANT VARCHAR2(100) := 'Classic Dev';   -- the Company name shown in Classic Staff Master
  phones NUMBER := 0;
BEGIN
  FOR p IN (SELECT CTRL_ID, CASE WHEN TRIM(UNIT) IS NULL THEN 'VB' ELSE 'MVC' END AS MD FROM MOBILE_CONTROL
             WHERE UPPER(TRIM(CLIENT_NAME_DISPLAY)) = UPPER(c_company)) LOOP
    -- a copy of the default 'user-login' (and 'machine') setting for this phone row, if it has none of its own
    FOR k IN (SELECT 'user-login' AS ITEM_KEY FROM DUAL UNION ALL SELECT 'machine' FROM DUAL) LOOP
      INSERT INTO MOBILE_MASTER_CONFIG (CFG_ID, CTRL_ID, APP_MODE, SEQ_NO, ITEM_KEY, DESCRIPTION, OP_TYPE, SCHEMA_SOURCE, TABLE_NAME, COLUMN_LIST, ALIASES,
             FILTER_COLUMN, FILTER_VALUES, UNIT_FILTER, REQUIRE_LISTING, ALLOW_CLIENTS, UPDATE_KEY_COL, UPDATE_COL, UPDATE_MAXLEN, ACTIVE, REMARKS, OPTIONS, DOC_YEAR_FILTER)
      SELECT SEQ_MOBILE_MASTER_CONFIG.NEXTVAL, p.CTRL_ID, APP_MODE, SEQ_NO, ITEM_KEY, DESCRIPTION, OP_TYPE, SCHEMA_SOURCE, TABLE_NAME, COLUMN_LIST, ALIASES,
             FILTER_COLUMN, FILTER_VALUES, UNIT_FILTER, REQUIRE_LISTING, ALLOW_CLIENTS, UPDATE_KEY_COL, UPDATE_COL, UPDATE_MAXLEN, ACTIVE, REMARKS, OPTIONS, DOC_YEAR_FILTER
        FROM MOBILE_MASTER_CONFIG d
       WHERE d.CTRL_ID IS NULL AND d.APP_MODE = p.MD AND d.ITEM_KEY = k.ITEM_KEY
         AND NOT EXISTS (SELECT 1 FROM MOBILE_MASTER_CONFIG o WHERE o.CTRL_ID = p.CTRL_ID AND o.APP_MODE = p.MD AND o.ITEM_KEY = k.ITEM_KEY);
    END LOOP;

    -- PhoneCheck=None (replaces any PhoneCheck set before)
    UPDATE MOBILE_MASTER_CONFIG
       SET OPTIONS = CASE WHEN OPTIONS IS NULL THEN 'PhoneColumn=PHONE_ID;PhoneFormat=Hmac'
                          ELSE REGEXP_REPLACE(OPTIONS, ';?PhoneCheck=[A-Za-z]*', '') END || ';PhoneCheck=None'
     WHERE CTRL_ID = p.CTRL_ID AND APP_MODE = p.MD AND ITEM_KEY = 'user-login';
    UPDATE MOBILE_MASTER_CONFIG SET ACTIVE = 'N' WHERE CTRL_ID = p.CTRL_ID AND APP_MODE = p.MD AND ITEM_KEY = 'machine';
    phones := phones + 1;
  END LOOP;

  IF phones = 0 THEN
    RAISE_APPLICATION_ERROR(-20005, 'No phone row in MOBILE_CONTROL has the company name ' || c_company || '. Nothing was changed.');
  END IF;
  COMMIT;
  DBMS_OUTPUT.PUT_LINE(phones || ' phone row(s) of ' || c_company || ' use PhoneCheck=None.');
END;
/

-- check: user-login shows PhoneCheck=None, machine shows ACTIVE = N, for this company's CTRL_ID rows
SELECT CTRL_ID, APP_MODE, ITEM_KEY, ACTIVE, OPTIONS FROM MOBILE_MASTER_CONFIG WHERE ITEM_KEY IN ('user-login', 'machine') ORDER BY ITEM_KEY, APP_MODE, CTRL_ID;

-- Back to one phone per user for this company:
--   UPDATE MOBILE_MASTER_CONFIG SET OPTIONS = REPLACE(OPTIONS, ';PhoneCheck=None', '')
--    WHERE ITEM_KEY = 'user-login' AND CTRL_ID IN (SELECT CTRL_ID FROM MOBILE_CONTROL WHERE UPPER(TRIM(CLIENT_NAME_DISPLAY)) = 'CLASSIC DEV');
--   COMMIT;

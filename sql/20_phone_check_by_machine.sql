-- One ERP user on MORE THAN ONE phone, with the tables that already exist. Run on the CLIENT database, connected as CLASSICNEW, after
-- sql\07_machine_check.sql and sql\15_client_phone_login.sql. Run Script (F5). Idempotent: safe to run again.
-- Agreed 15-Dec-2026. No new table and no new column: only the setting PhoneCheck=Machine in MOBILE_MASTER_CONFIG (user-login, OPTIONS).
--   With it:     the phone must be on a machine in M_MACHINE (PHONE_ID) for its LOCA / UNIT, and the user + password must be right in USER_JAG.
--                USER_JAG.PHONE_ID is not looked at: any ERP user with the role and the unit access can log in on any registered phone.
--                API 2 checks both on EVERY call: a phone taken off its machine, or a user taken out of USER_JAG, stops at once.
--   Without it:  as before, one phone per user (USER_JAG.PHONE_ID).
-- It changes EVERY company of this database. Needs the API 2 of 15-Dec-2026 or later; an older API 2 ignores the setting (one phone per user).
-- Back to one phone per user:  UPDATE MOBILE_MASTER_CONFIG SET OPTIONS = REPLACE(OPTIONS, ';PhoneCheck=Machine', '') WHERE ITEM_KEY = 'user-login'; COMMIT;
-- If MOBILE_MASTER_CONFIG lives in API 2's own login schema (sql\03_client_mobile_master_config.sql), run this connected as that login and
-- without the ALTER SESSION line.
SET SERVEROUTPUT ON
ALTER SESSION SET CURRENT_SCHEMA = CLASSICNEW;

DECLARE
  n NUMBER;
BEGIN
  -- the machine check must be on, otherwise no phone could be checked (API 2 would refuse every login)
  SELECT COUNT(*) INTO n FROM MOBILE_MASTER_CONFIG u
   WHERE u.ITEM_KEY = 'user-login' AND u.ACTIVE = 'Y'
     AND NOT EXISTS (SELECT 1 FROM MOBILE_MASTER_CONFIG m WHERE m.ITEM_KEY = 'machine' AND m.OP_TYPE = 'CONTROL' AND m.ACTIVE = 'Y'
                        AND m.APP_MODE = u.APP_MODE AND (m.CTRL_ID IS NULL OR m.CTRL_ID = u.CTRL_ID));
  IF n > 0 THEN
    RAISE_APPLICATION_ERROR(-20004, 'The machine check is off for ' || n || ' user-login row(s): run sql\07_machine_check.sql first. Nothing was changed.');
  END IF;

  -- PhoneTable: a setting of a version that was never released (table USER_JAG_PHONE); taken out if it was tried
  UPDATE MOBILE_MASTER_CONFIG SET OPTIONS = REPLACE(OPTIONS, ';PhoneTable=USER_JAG_PHONE', '')
   WHERE ITEM_KEY = 'user-login' AND OPTIONS LIKE '%;PhoneTable=USER_JAG_PHONE%';
  UPDATE MOBILE_MASTER_CONFIG SET OPTIONS = CASE WHEN OPTIONS IS NULL THEN 'PhoneColumn=PHONE_ID;PhoneFormat=Hmac' ELSE OPTIONS END || ';PhoneCheck=Machine'
   WHERE ITEM_KEY = 'user-login' AND (OPTIONS IS NULL OR OPTIONS NOT LIKE '%PhoneCheck=%');
  DBMS_OUTPUT.PUT_LINE(SQL%ROWCOUNT || ' user-login row(s) switched to PhoneCheck=Machine (0 = it was done before).');
  COMMIT;
END;
/

-- check: every user-login row shows PhoneCheck=Machine, every machine row shows ACTIVE = Y
SELECT ITEM_KEY, APP_MODE, CTRL_ID, ACTIVE, OPTIONS FROM MOBILE_MASTER_CONFIG WHERE ITEM_KEY IN ('user-login', 'machine') ORDER BY ITEM_KEY, APP_MODE, CTRL_ID;

-- Only if the table USER_JAG_PHONE was created on this database while it was tried (it is not used any more):
-- DROP TABLE CLASSICNEW.USER_JAG_PHONE;

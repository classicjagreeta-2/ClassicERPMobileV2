-- PERMANENT FIX, run ONCE per database: no phone check at the client, for VB and MVC, for OLD phone entries and every NEW one (30-Dec-2026, production database JAGUAR).
-- After it, a new phone needs no SQL and no "Register at client": Staff Master > New, Activate on the phone, log in.
--   * the DEFAULT settings (CTRL_ID empty: used by every entry without its own setting, so by new phones) and
--   * the settings existing entries have of their own
--   both get: 'machine' off (M_MACHINE is not read) and 'user-login' PhoneCheck=None (USER_JAG.PHONE_ID is not looked at).
-- Not touched: M_MACHINE, USER_JAG, MOBILE_CONTROL. User, role, password and unit access are still checked.
-- APPLIES TO EVERY COMPANY IN THIS DATABASE: any ERP user with access can log in on any phone API 1 has activated, and a deleted phone that is
-- already logged in can go on up to DataApi__SignInMaxDays (90 days). Replaces sql\23 and sql\26 here.
-- NEEDS API 2 of 22-Dec-2026 or later on the server; an older one answers "This phone is not registered for any user".
-- Do not run sql\07, sql\20 or sql\21 afterwards: they bring the phone check back.
-- Run connected to JAGUAR as CLASSICNEW, with Run Script (F5). It commits by itself; any error = nothing is changed. Safe to run again.
-- KEEP THE "BEFORE" LINES of the first run: they are what is needed to go back.
SET SERVEROUTPUT ON SIZE UNLIMITED
ALTER SESSION SET CURRENT_SCHEMA = CLASSICNEW;

DECLARE
  c_database CONSTANT VARCHAR2(30) := 'JAGUAR';   -- it stops in any other database, so a live client is not changed by mistake
  v_db VARCHAR2(200) := UPPER(SYS_CONTEXT('USERENV', 'DB_NAME')); v_service VARCHAR2(200) := UPPER(SYS_CONTEXT('USERENV', 'SERVICE_NAME'));
  n NUMBER; n_mach NUMBER; n_login NUMBER;
BEGIN
  IF NVL(v_db, '-') <> c_database AND NVL(v_service, '-') <> c_database AND NVL(v_service, '-') NOT LIKE c_database || '.%' THEN
    RAISE_APPLICATION_ERROR(-20001, 'This is database ' || v_db || ' (service ' || v_service || '), not ' || c_database || '. Nothing was changed.');
  END IF;

  -- new phones use the default login setting: it must be there and active for VB and for MVC
  FOR m IN (SELECT 'VB' AS MD FROM DUAL UNION ALL SELECT 'MVC' FROM DUAL) LOOP
    SELECT COUNT(*) INTO n FROM MOBILE_MASTER_CONFIG WHERE CTRL_ID IS NULL AND APP_MODE = m.MD AND ITEM_KEY = 'user-login' AND NVL(ACTIVE, 'Y') <> 'N';
    IF n = 0 THEN
      RAISE_APPLICATION_ERROR(-20002, 'The default user-login setting for ' || m.MD || ' is missing or off (sql\15_client_phone_login.sql). Nothing was changed.');
    END IF;
  END LOOP;

  FOR r IN (SELECT CFG_ID, CTRL_ID, APP_MODE, ITEM_KEY, ACTIVE, OPTIONS FROM MOBILE_MASTER_CONFIG
             WHERE ITEM_KEY IN ('machine', 'user-login') ORDER BY ITEM_KEY, APP_MODE, CTRL_ID NULLS FIRST) LOOP
    DBMS_OUTPUT.PUT_LINE('BEFORE  CFG_ID=' || r.CFG_ID || '  ' || CASE WHEN r.CTRL_ID IS NULL THEN 'default' ELSE 'entry ' || r.CTRL_ID END || '  ' || r.APP_MODE ||
      '  ' || r.ITEM_KEY || '  ACTIVE=' || r.ACTIVE || '  OPTIONS=' || r.OPTIONS);
  END LOOP;

  UPDATE MOBILE_MASTER_CONFIG SET ACTIVE = 'N' WHERE ITEM_KEY = 'machine' AND NVL(ACTIVE, 'Y') <> 'N';
  n_mach := SQL%ROWCOUNT;
  UPDATE MOBILE_MASTER_CONFIG
     SET OPTIONS = CASE WHEN TRIM(OPTIONS) IS NULL THEN 'PhoneColumn=PHONE_ID;PhoneFormat=Hmac'
                        ELSE REGEXP_REPLACE(OPTIONS, ';? *PhoneCheck *= *[A-Za-z]*', '', 1, 0, 'i') END || ';PhoneCheck=None'
   WHERE ITEM_KEY = 'user-login' AND (OPTIONS IS NULL OR NOT REGEXP_LIKE(OPTIONS, 'PhoneCheck *= *None', 'i'));
  n_login := SQL%ROWCOUNT;
  COMMIT;
  DBMS_OUTPUT.PUT_LINE('DONE: ' || n_mach || ' machine setting(s) switched off, ' || n_login || ' login setting(s) set to PhoneCheck=None (0 and 0 = it was done before).');
EXCEPTION WHEN OTHERS THEN
  ROLLBACK;
  DBMS_OUTPUT.PUT_LINE('STOPPED, nothing was changed.');
  RAISE;
END;
/

-- check: every line must say OK
SELECT CASE WHEN (ITEM_KEY = 'machine' AND ACTIVE = 'N') OR (ITEM_KEY = 'user-login' AND REGEXP_LIKE(OPTIONS, 'PhoneCheck *= *None', 'i')) THEN 'OK' ELSE 'NOT OK' END AS RESULT,
       NVL(TO_CHAR(CTRL_ID), 'default') AS ENTRY, APP_MODE, ITEM_KEY, ACTIVE, OPTIONS
  FROM CLASSICNEW.MOBILE_MASTER_CONFIG WHERE ITEM_KEY IN ('machine', 'user-login') ORDER BY ITEM_KEY, APP_MODE, CTRL_ID NULLS FIRST;

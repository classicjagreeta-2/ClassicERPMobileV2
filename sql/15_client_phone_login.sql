-- Phone login at the CLIENT (run on each client database, e.g. Bengal Tea; for the central test database that is CLASSICNEW).
-- Idempotent. Agreed 08-Dec-2026 (docs\Mobile-Activation-API-Changes.docx, Step 5):
--   1. USER_JAG.PHONE_ID          the phone issued to the user, ENCRYPTED: HMAC-SHA256 of the Phone ID (upper case, letters and digits only)
--                                 with the client's own key DataApi__PhoneIdKey (set on this client's API 2), stored as 64 hex characters.
--                                 The same phone always gives the same value, so API 2 compares without decrypting; it cannot be read back.
--                                 (Decided 09-Dec-2026: the existing PHONE_ID column, widened to 100 if shorter than 64; the earlier
--                                 MOBILE_PHONE_ID column is moved into PHONE_ID and dropped.)
--   2. M_MACHINE.PHONE_ID         the SAME encrypted value as USER_JAG.PHONE_ID (64 hex characters; the column must hold 64) on the phone's
--                                 machine row for the LOCA / UNIT (sql\07_machine_check.sql). The machine row itself is created in the ERP.
--                                 API 2 compares it encrypted too; machine item OPTIONS PhoneFormat=Plain = Phone ID in clear (test only).
--                                 Part 2b below widens it to 100 in EVERY company schema of this database whose M_MACHINE.PHONE_ID is
--                                 shorter than 64 (ORA-12899 "value too large ... M_MACHINE.PHONE_ID" in Classic Staff Master otherwise).
--   Both are written by Classic Staff Master > Register at client after the phone is activated in MOBILE_CONTROL (sql\14_phone_activation.sql).
--   3. Transaction tables         PHONE_ID and APP_USER (stamped by API 2 from the signed token), RECEIVED_DT (server time of arrival).
--                                 U_ENTDT now holds the phone's date-time at entry (sent by the new APK as u_entdt).
--   4. MOBILE_MASTER_CONFIG       user-login (password + phone columns), user-schema-link (no rows = all units), import-eye (5-day rule).
-- USER_JAG / IMPORT_EYE are in CLASSICNEW of the client database (SCHEMA_SOURCE of the items). If MOBILE_MASTER_CONFIG lives in API 2's
-- own login schema (sql\03_client_mobile_master_config.sql), run part 4 connected as that login instead.
ALTER SESSION SET CURRENT_SCHEMA = CLASSICNEW;

DECLARE
  PROCEDURE add_col(p_tab VARCHAR2, p_col VARCHAR2, p_def VARCHAR2) IS
    c NUMBER;
  BEGIN
    SELECT COUNT(*) INTO c FROM user_tables WHERE table_name = p_tab;
    IF c = 0 THEN RETURN; END IF;   -- a client without that table: nothing to do
    SELECT COUNT(*) INTO c FROM user_tab_columns WHERE table_name = p_tab AND column_name = p_col;
    IF c = 0 THEN EXECUTE IMMEDIATE 'ALTER TABLE ' || p_tab || ' ADD (' || p_col || ' ' || p_def || ')'; END IF;
  END;
BEGIN
  -- 1. the encrypted Phone ID of the user's phone (one phone per user; several phones per user: sql\20_phone_check_by_machine.sql afterwards): USER_JAG.PHONE_ID (added only if the ERP table has none)
  add_col('USER_JAG', 'PHONE_ID', 'VARCHAR2(100)');

  -- 3. transaction stamps (IMPORT_EYE; add the same three columns to every table loaded through POST /mobile/v1/upload/{key},
  --    and to M_EMPL_FACERECOGNITION / M_EMPL_FACE_CONSENT if they should be stamped too: API 2 fills them only where they exist)
  add_col('IMPORT_EYE', 'PHONE_ID',    'VARCHAR2(60)');
  add_col('IMPORT_EYE', 'APP_USER',    'VARCHAR2(30)');
  add_col('IMPORT_EYE', 'RECEIVED_DT', 'DATE DEFAULT SYSDATE');
END;
/

-- 1b. USER_JAG.PHONE_ID must hold 64 characters (the encrypted value); then move MOBILE_PHONE_ID (earlier version of this script) into it
--     and drop MOBILE_PHONE_ID and its index. Stops, changing nothing more, if a user has a different value in both columns.
DECLARE
  n NUMBER; t VARCHAR2(30); l NUMBER;
BEGIN
  SELECT COUNT(*) INTO n FROM user_tables WHERE table_name = 'USER_JAG';
  IF n = 0 THEN RETURN; END IF;
  SELECT data_type, data_length INTO t, l FROM user_tab_columns WHERE table_name = 'USER_JAG' AND column_name = 'PHONE_ID';
  IF t NOT IN ('VARCHAR2', 'NVARCHAR2', 'CHAR') THEN
    RAISE_APPLICATION_ERROR(-20001, 'USER_JAG.PHONE_ID is ' || t || ': it must be text to hold the encrypted Phone ID.');
  END IF;
  IF l < 64 THEN EXECUTE IMMEDIATE 'ALTER TABLE USER_JAG MODIFY (PHONE_ID VARCHAR2(100))'; END IF;

  SELECT COUNT(*) INTO n FROM user_tab_columns WHERE table_name = 'USER_JAG' AND column_name = 'MOBILE_PHONE_ID';
  IF n > 0 THEN
    EXECUTE IMMEDIATE 'SELECT COUNT(*) FROM USER_JAG WHERE TRIM(MOBILE_PHONE_ID) IS NOT NULL AND TRIM(PHONE_ID) IS NOT NULL ' ||
                      'AND TRIM(PHONE_ID) <> TRIM(MOBILE_PHONE_ID)' INTO n;
    IF n > 0 THEN
      RAISE_APPLICATION_ERROR(-20002, n || ' USER_JAG row(s) have a different value in PHONE_ID and MOBILE_PHONE_ID: fix them by hand, then run again.');
    END IF;
    EXECUTE IMMEDIATE 'UPDATE USER_JAG SET PHONE_ID = TRIM(MOBILE_PHONE_ID) WHERE TRIM(MOBILE_PHONE_ID) IS NOT NULL AND TRIM(PHONE_ID) IS NULL';
    COMMIT;
    SELECT COUNT(*) INTO n FROM user_indexes WHERE index_name = 'IX_USER_JAG_MOBILE_PHONE';
    IF n > 0 THEN EXECUTE IMMEDIATE 'DROP INDEX IX_USER_JAG_MOBILE_PHONE'; END IF;
    EXECUTE IMMEDIATE 'ALTER TABLE USER_JAG DROP COLUMN MOBILE_PHONE_ID';
  END IF;

  SELECT COUNT(*) INTO n FROM user_ind_columns WHERE table_name = 'USER_JAG' AND column_name = 'PHONE_ID';
  IF n = 0 THEN EXECUTE IMMEDIATE 'CREATE INDEX IX_USER_JAG_PHONE ON USER_JAG (PHONE_ID)'; END IF;
END;
/

-- 2b. M_MACHINE.PHONE_ID must hold 64 characters too (the same encrypted value), in every company schema (PAY_BOUGHTLEAF2027, ...).
--     Widened to VARCHAR2(100): only the maximum length changes, the data is kept. Covers every M_MACHINE this login can see; one it may
--     not alter (needs ALTER ANY TABLE, or run as that schema / a DBA) is listed with the statement to run, and the rest still go on.
SET SERVEROUTPUT ON
DECLARE
  done NUMBER := 0;
BEGIN
  FOR m IN (SELECT owner, data_type, data_length FROM all_tab_columns
             WHERE table_name = 'M_MACHINE' AND column_name = 'PHONE_ID' ORDER BY owner) LOOP
    IF m.data_type NOT IN ('VARCHAR2', 'NVARCHAR2', 'CHAR') THEN
      DBMS_OUTPUT.PUT_LINE(m.owner || '.M_MACHINE.PHONE_ID is ' || m.data_type || ': change it to VARCHAR2(100) by hand.');
    ELSIF m.data_length < 64 THEN
      BEGIN
        EXECUTE IMMEDIATE 'ALTER TABLE "' || m.owner || '".M_MACHINE MODIFY (PHONE_ID VARCHAR2(100))';
        DBMS_OUTPUT.PUT_LINE(m.owner || '.M_MACHINE.PHONE_ID widened from ' || m.data_length || ' to 100.');
        done := done + 1;
      EXCEPTION WHEN OTHERS THEN
        DBMS_OUTPUT.PUT_LINE(m.owner || '.M_MACHINE.PHONE_ID NOT widened (' || SQLERRM || '). Run as ' || m.owner || ' or a DBA:');
        DBMS_OUTPUT.PUT_LINE('  ALTER TABLE ' || m.owner || '.M_MACHINE MODIFY (PHONE_ID VARCHAR2(100));');
      END;
    END IF;
  END LOOP;
  DBMS_OUTPUT.PUT_LINE('M_MACHINE.PHONE_ID: ' || done || ' widened.');
END;
/

-- 4. MOBILE_MASTER_CONFIG items (all companies of this database; copy a row with CTRL_ID set to change one company only)
--  user-login:  ACTIVE = Y.  OPTIONS:
--      PhoneColumn=PHONE_ID;PhoneFormat=Hmac   (PhoneFormat=Plain only for a test database: the Phone ID in clear)
--      (API 2 now ALWAYS checks the password this way; the PasswordColumn / PasswordFormat options below are ignored, kept only for reference)
--      PasswordColumn=ACCESS_STR;PasswordFormat=ClassicErp   the ERP's own sign-in (ClassicERPCoreAPI UserService.Authenticate):
--      USER_JAG.ACCESS_STR holds the password encoded with a key made from USER_ORA; API 2 decodes it the same way and compares
--      (upper / lower case matter). USER_JAG.PASSWORD (only "*" characters) and REMARKS are NOT used (decided 09-Dec-2026).
--      With PhoneColumn (or PasswordColumn) set, the user list is never served to phones as a master (GET /mobile/v1/masters/user-login = 404).
--      ACTIVE is switched on for the DEFAULT rows only (CTRL_ID NULL): a company with its own row keeps its choice
--      (e.g. CLASSICDEV CTRL_ID 5 / JST, sql\test\08_jst_mobile_control_only.sql, has no USER_JAG check).
UPDATE MOBILE_MASTER_CONFIG
   SET OPTIONS = 'PhoneColumn=PHONE_ID;PhoneFormat=Hmac'
 WHERE ITEM_KEY = 'user-login' AND (OPTIONS IS NULL OR OPTIONS NOT LIKE '%PhoneColumn=%');
-- rows set up by the earlier version of this script
UPDATE MOBILE_MASTER_CONFIG SET OPTIONS = REPLACE(OPTIONS, 'PhoneColumn=MOBILE_PHONE_ID', 'PhoneColumn=PHONE_ID')
 WHERE ITEM_KEY = 'user-login' AND OPTIONS LIKE '%PhoneColumn=MOBILE_PHONE_ID%';
-- REMARKS is not used for the password: take out the earlier PasswordColumn=REMARKS setting and the old PASSWORD=REMARKS alias
UPDATE MOBILE_MASTER_CONFIG SET OPTIONS = REPLACE(REPLACE(OPTIONS, 'PasswordColumn=REMARKS;PasswordFormat=Plain;', ''), 'PasswordColumn=REMARKS;', '')
 WHERE ITEM_KEY = 'user-login' AND OPTIONS LIKE '%PasswordColumn=REMARKS%';
UPDATE MOBILE_MASTER_CONFIG SET ALIASES = NULL WHERE ITEM_KEY = 'user-login' AND UPPER(ALIASES) = 'PASSWORD=REMARKS';
-- the ERP password: USER_JAG.ACCESS_STR, decoded like the ERP does (an earlier PASSWORD / Plain setting of this script is replaced)
UPDATE MOBILE_MASTER_CONFIG SET OPTIONS = REPLACE(OPTIONS, 'PasswordColumn=PASSWORD;PasswordFormat=Plain', 'PasswordColumn=ACCESS_STR;PasswordFormat=ClassicErp')
 WHERE ITEM_KEY = 'user-login' AND OPTIONS LIKE '%PasswordColumn=PASSWORD;PasswordFormat=Plain%';
UPDATE MOBILE_MASTER_CONFIG SET OPTIONS = OPTIONS || ';PasswordColumn=ACCESS_STR;PasswordFormat=ClassicErp'
 WHERE ITEM_KEY = 'user-login' AND OPTIONS NOT LIKE '%PasswordColumn=%';
UPDATE MOBILE_MASTER_CONFIG SET ACTIVE = 'Y' WHERE ITEM_KEY = 'user-login' AND CTRL_ID IS NULL AND ACTIVE <> 'Y';

--  user-schema-link:  rows for USER_ORA = the user, LOCA = the phone's LOCA, MODULE_CODE = GP.  No rows = all units of that LOCA;
--      rows = only their UNITs (MVC: the phone's UNIT must be one of them, else 403 no-unit-access).
--      UNIT_FILTER = N: the units are read, not filtered.  OPTIONS: UnitColumn=UNIT;LocaColumn=LOCA (LocaColumn= empty = no LOCA filter).
UPDATE MOBILE_MASTER_CONFIG
   SET UNIT_FILTER = 'N', FILTER_COLUMN = NVL(FILTER_COLUMN, 'MODULE_CODE'), FILTER_VALUES = NVL(FILTER_VALUES, 'GP'),
       OPTIONS = CASE WHEN OPTIONS IS NULL THEN 'UnitColumn=UNIT;LocaColumn=LOCA' ELSE OPTIONS END
 WHERE ITEM_KEY = 'user-schema-link';
UPDATE MOBILE_MASTER_CONFIG SET ACTIVE = 'Y' WHERE ITEM_KEY = 'user-schema-link' AND CTRL_ID IS NULL AND ACTIVE <> 'Y';

--  import-eye (and any upload item that has TRANSDATE): Mobile Date - 5 days <= Transaction Date <= Mobile Date
UPDATE MOBILE_MASTER_CONFIG SET OPTIONS = OPTIONS || ';MaxDaysBack=5'
 WHERE ITEM_KEY = 'import-eye' AND OPTIONS IS NOT NULL AND OPTIONS NOT LIKE '%MaxDaysBack=%';
UPDATE MOBILE_MASTER_CONFIG SET OPTIONS = 'MaxRows=500;SkipDuplicates=Y;MaxDaysBack=5'
 WHERE ITEM_KEY = 'import-eye' AND OPTIONS IS NULL;

--  machine: no change (ACTIVE = Y, sql\07_machine_check.sql)
COMMIT;

-- ---------------------------------------------------------------------------------------------------------------------------------
-- Registering a phone at the client. Normally done with tools\ClassicStaffMaster > Register at client, after the phone is activated in
-- MOBILE_CONTROL: it encrypts the Phone ID itself (the Phone ID key and the client database login are typed in, never saved).
-- Its client database login needs: SELECT, UPDATE on CLASSICNEW.USER_JAG; SELECT, UPDATE on <company schema>.M_MACHINE; SELECT on ALL_TAB_COLUMNS.
--
-- The same by hand in SQL needs EXECUTE on DBMS_CRYPTO (Oracle 12c or later). '&phone_key' = the Phone ID in upper case, letters and digits only
-- (e.g. F2FF 51F2 157F 814D -> F2FF51F2157F814D); '&phone_id_key' = the value of DataApi__PhoneIdKey on this client's API 2.
--
-- UPDATE USER_JAG
--    SET PHONE_ID = RAWTOHEX(DBMS_CRYPTO.MAC(UTL_I18N.STRING_TO_RAW('&phone_key', 'AL32UTF8'), DBMS_CRYPTO.HMAC_SH256,
--                                                   UTL_I18N.STRING_TO_RAW('&phone_id_key', 'AL32UTF8')))
--  WHERE UPPER(TRIM(USER_ORA)) = UPPER('&erp_user');
-- UPDATE <company schema>.M_MACHINE
--    SET PHONE_ID = RAWTOHEX(DBMS_CRYPTO.MAC(UTL_I18N.STRING_TO_RAW('&phone_key', 'AL32UTF8'), DBMS_CRYPTO.HMAC_SH256,
--                                            UTL_I18N.STRING_TO_RAW('&phone_id_key', 'AL32UTF8')))
--  WHERE LOCA = '<LOCA>' AND UNIT = '<UNIT>' AND TRIM(CODE) = '<machine code>';
--        (VB company: no UNIT condition; one machine per phone - clear PHONE_ID on any other machine that has it)
-- COMMIT;
-- Blocking at the client (Classic Staff Master: Remove phone from user / Take phone off machine):
--   UPDATE USER_JAG SET PHONE_ID = NULL WHERE UPPER(TRIM(USER_ORA)) = UPPER('&erp_user');
--   UPDATE <company schema>.M_MACHINE SET PHONE_ID = NULL WHERE LOCA = '<LOCA>' AND UNIT = '<UNIT>' AND TRIM(CODE) = '<machine code>';
--   (takes effect at the phone's next API 2 token refresh, within DataApi__TokenHours, default 24 h)

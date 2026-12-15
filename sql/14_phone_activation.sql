-- Phone activation (central, CLASSICNEW). Idempotent: safe to run again; it also removes PHONE_KEY if an earlier version added it.
-- Agreed 08-Dec-2026 (docs\Mobile-Activation-API-Changes.docx, Step 1, and the decisions of 08 / 09-Dec-2026):
--   The APK shows only its Phone ID. Classic staff activate the phone manually with tools\ClassicStaffMaster: ONE MOBILE_CONTROL row per
--   phone, copied from the company row (LOCA / UNIT, API 2 address and key ...), with PHONE_ID filled, ACTIVATED_BY = 'CLASSIC'
--   and USER_ID, PASSWORD_HASH, API_KEY_HASH blank. Nothing is activated automatically.
--   A PHONE ROW = USER_ID blank and PHONE_ID filled (company rows always have a USER_ID login).
--   PHONE_ID of a phone row is stored as letters and digits only, upper case (F2FF 51F2 157F 814D -> F2FF51F2157F814D); API 1 checks
--   PHONE_ID and ignores spaces, dashes and case, so an ID typed by hand also matches.
--   The phone's ERP user is NOT kept here: it is in the client's USER_JAG.PHONE_ID (encrypted), checked by API 2 at login.
--   The phone then calls API 1 POST /gateway/v1/activate (x-api-key + x-device-id only) and collects its secret key ONCE
--   (SECRET_HASH is filled). It renews with POST /gateway/v1/renew (x-device-id + x-device-secret) about every 90 days.
-- Blocking: STATUS = 'N' (stops at the next renewal) and remove the phone from the client's USER_JAG (stops at the next API 2 call).
-- Re-issue (reinstalled app, lost key): SECRET_HASH / SECRET_ENC = NULL, the phone presses Activate again.
-- Delete: the phone row is removed for good; the phone then counts as never activated. A company row (USER_ID filled) can be deleted too, after
-- typing its login: its own MOBILE_MASTER_CONFIG rows (CTRL_ID = the company) go with it.
-- Classic Staff Master does all of this (New / Delete / Activate phone / Deactivate / Re-enable / Re-issue activation / Register at client).
ALTER SESSION SET CURRENT_SCHEMA = CLASSICNEW;

DECLARE
  PROCEDURE add_col(p_col VARCHAR2, p_def VARCHAR2) IS
    c NUMBER;
  BEGIN
    SELECT COUNT(*) INTO c FROM user_tab_columns WHERE table_name = 'MOBILE_CONTROL' AND column_name = p_col;
    IF c = 0 THEN EXECUTE IMMEDIATE 'ALTER TABLE MOBILE_CONTROL ADD (' || p_col || ' ' || p_def || ')'; END IF;
  END;
BEGIN
  -- PHONE_ID (exists): the Phone ID of a phone row, letters and digits only, upper case
  add_col('SECRET_HASH',      'VARCHAR2(100)');   -- SHA-256 of the phone's secret key; blank = not collected yet
  add_col('SECRET_ENC',       'VARCHAR2(200)');   -- the same secret encrypted (AES-256-GCM, Gateway__SecretEncKey); blank = key not set on API 1.
                                                  -- Read back only by Classic Staff Master's Decode button (off unless switched on in its config).
  add_col('LAST_RENEWED',     'DATE');            -- last successful renewal through API 1
  add_col('ACTIVATED_BY',     'VARCHAR2(30)');    -- always 'CLASSIC' (fixed in Classic Staff Master)
  add_col('ACTIVATED_ON',     'DATE');
  add_col('APK_RELEASE',      'VARCHAR2(20)');    -- APK release (Gateway__ApkKeys name) whose API key activated the phone
END;
/

-- PHONE_KEY is not used: an earlier version of this script added it. Its value moves into PHONE_ID (for phone rows), then its indexes
-- and the column are dropped, and the company-login index is put back as sql\01_mobile_control.sql made it.
DECLARE
  n NUMBER;
  has_key BOOLEAN := FALSE;
BEGIN
  SELECT COUNT(*) INTO n FROM user_tab_columns WHERE table_name = 'MOBILE_CONTROL' AND column_name = 'PHONE_KEY';
  IF n > 0 THEN
    EXECUTE IMMEDIATE 'UPDATE MOBILE_CONTROL SET PHONE_ID = PHONE_KEY WHERE PHONE_KEY IS NOT NULL AND (USER_ID IS NULL OR TRIM(USER_ID) IS NULL)';
    COMMIT;
  END IF;
  FOR i IN (SELECT index_name FROM user_indexes WHERE index_name IN ('UX_MOBCTL_ACTIVE_PHONE', 'IX_MOBCTL_PHONE_KEY')) LOOP
    EXECUTE IMMEDIATE 'DROP INDEX ' || i.index_name;
  END LOOP;
  -- (COLUMN_EXPRESSION is a LONG: read it in PL/SQL, it cannot be compared in SQL)
  FOR e IN (SELECT column_expression FROM user_ind_expressions WHERE index_name = 'UX_MOBCTL_ACTIVE_USER') LOOP
    IF INSTR(UPPER(e.column_expression), 'PHONE_KEY') > 0 THEN has_key := TRUE; END IF;
  END LOOP;
  IF has_key THEN
    EXECUTE IMMEDIATE 'DROP INDEX UX_MOBCTL_ACTIVE_USER';
    EXECUTE IMMEDIATE q'[CREATE UNIQUE INDEX UX_MOBCTL_ACTIVE_USER ON MOBILE_CONTROL (CASE WHEN STATUS = 'Y' THEN UPPER(USER_ID) END)]';
  END IF;
  IF n > 0 THEN EXECUTE IMMEDIATE 'ALTER TABLE MOBILE_CONTROL DROP COLUMN PHONE_KEY'; END IF;
END;
/

-- Phone rows keep PHONE_ID as letters and digits only, upper case (rows typed by hand before this script)
UPDATE MOBILE_CONTROL SET PHONE_ID = UPPER(REGEXP_REPLACE(PHONE_ID, '[^A-Za-z0-9]', ''))
 WHERE (USER_ID IS NULL OR TRIM(USER_ID) IS NULL) AND PHONE_ID IS NOT NULL
   AND PHONE_ID <> UPPER(REGEXP_REPLACE(PHONE_ID, '[^A-Za-z0-9]', ''));
COMMIT;

DECLARE n NUMBER; BEGIN
  -- one ACTIVE row per phone (phone rows only: USER_ID blank)
  SELECT COUNT(*) INTO n FROM user_indexes WHERE index_name = 'UX_MOBCTL_ACTIVE_PHONE_ID';
  IF n = 0 THEN
    EXECUTE IMMEDIATE q'[CREATE UNIQUE INDEX UX_MOBCTL_ACTIVE_PHONE_ID ON MOBILE_CONTROL
                         (CASE WHEN STATUS = 'Y' AND TRIM(USER_ID) IS NULL THEN PHONE_ID END)]';
  END IF;
  SELECT COUNT(*) INTO n FROM user_indexes WHERE index_name = 'IX_MOBCTL_PHONE_ID';
  IF n = 0 THEN EXECUTE IMMEDIATE 'CREATE INDEX IX_MOBCTL_PHONE_ID ON MOBILE_CONTROL (PHONE_ID)'; END IF;
END;
/

-- MOBILE_AUDIT is not used any more (decided 09-Dec-2026): API 1 writes refusals to its own log, Classic Staff Master keeps no log.
-- Dropped here with its sequence (and its index IX_MOBAUD_TIME), all created by sql\11_device_activation.sql. Its rows are lost:
-- export them first if they are needed.
DECLARE n NUMBER; BEGIN
  SELECT COUNT(*) INTO n FROM user_tables WHERE table_name = 'MOBILE_AUDIT';
  IF n > 0 THEN EXECUTE IMMEDIATE 'DROP TABLE MOBILE_AUDIT PURGE'; END IF;
  SELECT COUNT(*) INTO n FROM user_sequences WHERE sequence_name = 'SEQ_MOBILE_AUDIT';
  IF n > 0 THEN EXECUTE IMMEDIATE 'DROP SEQUENCE SEQ_MOBILE_AUDIT'; END IF;
END;
/

-- ---------------------------------------------------------------------------------------------------------------------------------
-- Activating a phone by SQL (normally done with tools\ClassicStaffMaster). Copies the company row &company_ctrl_id.
-- Fill the two values, run, COMMIT. The Phone ID is stored as letters and digits only, upper case.
--
-- INSERT INTO MOBILE_CONTROL (CTRL_ID, CLIENT_NAME_DISPLAY, LOCA, UNIT, MAIN_UNIT, SCHEMA_NAME, DOC_YEAR, IP_ADDRESS, HOSTED_PORT, API2_KEY,
--        TOKEN_MINUTES, DATABASE_PORT, DATABASE_NAME, STATUS, MOBILE_ACTIVE_DATE, MOBILE_VALIDITY, PHONE_ID, ACTIVATED_BY, ACTIVATED_ON)
-- SELECT SEQ_MOBILE_CONTROL.NEXTVAL, CLIENT_NAME_DISPLAY, LOCA, UNIT, MAIN_UNIT, SCHEMA_NAME, DOC_YEAR, IP_ADDRESS, HOSTED_PORT, API2_KEY,
--        TOKEN_MINUTES, DATABASE_PORT, DATABASE_NAME, 'Y', NVL(MOBILE_ACTIVE_DATE, TRUNC(SYSDATE)), MOBILE_VALIDITY,
--        UPPER(REGEXP_REPLACE('&phone_id', '[^A-Za-z0-9]', '')), 'CLASSIC', SYSDATE
--   FROM MOBILE_CONTROL WHERE CTRL_ID = &company_ctrl_id AND TRIM(USER_ID) IS NOT NULL AND STATUS = 'Y';
--
-- Block:        UPDATE MOBILE_CONTROL SET STATUS = 'N' WHERE PHONE_ID = 'F2FF51F2157F814D' AND TRIM(USER_ID) IS NULL AND STATUS = 'Y';
-- Re-issue:     UPDATE MOBILE_CONTROL SET SECRET_HASH = NULL, SECRET_ENC = NULL WHERE PHONE_ID = 'F2FF51F2157F814D' AND TRIM(USER_ID) IS NULL AND STATUS = 'Y';
-- Delete:       DELETE FROM MOBILE_CONTROL WHERE CTRL_ID = &phone_ctrl_id AND TRIM(USER_ID) IS NULL AND PHONE_ID IS NOT NULL;
-- Phone list:   SELECT CTRL_ID, PHONE_ID, CLIENT_NAME_DISPLAY, LOCA, UNIT, STATUS, ACTIVATED_ON, ACTIVATED_BY,
--                      CASE WHEN SECRET_HASH IS NULL THEN 'N' ELSE 'Y' END SECRET_COLLECTED,
--                      CASE WHEN SECRET_ENC IS NULL THEN 'N' ELSE 'Y' END DECODABLE, LAST_RENEWED, APK_RELEASE
--                 FROM MOBILE_CONTROL WHERE TRIM(USER_ID) IS NULL AND PHONE_ID IS NOT NULL ORDER BY CLIENT_NAME_DISPLAY, ACTIVATED_ON DESC;
-- The phone must ALSO be registered at the client (Classic Staff Master > Register at client, or the SQL in sql\15_client_phone_login.sql):
-- USER_JAG.PHONE_ID (encrypted) for its ERP user, and M_MACHINE.PHONE_ID (encrypted, the same value) on its machine for the LOCA / UNIT.
-- The CLASSICNEW login used by Classic Staff Master needs SELECT / INSERT / UPDATE / DELETE on MOBILE_CONTROL, SELECT / DELETE on MOBILE_MASTER_CONFIG, SELECT on SEQ_MOBILE_CONTROL
-- (it has them if it is CLASSICNEW itself).

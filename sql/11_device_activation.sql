-- Device activation (central, CLASSICNEW). Idempotent.
-- Every customer's APK carries the SAME app login / password / API key, so those only open the front gate (activate).
-- The customer and the phone are identified by:
--   MOBILE_ACTIVATION  one-time code the office issues for a customer (stored as a hash, expires, used once)
--   MOBILE_DEVICE      one row per activated phone: which customer it belongs to, its own secret (hash), status
--   MOBILE_AUDIT       every activation / renewal / reset / refusal   (NOT USED from 09-Dec-2026: dropped by sql\14_phone_activation.sql)
-- MOBILE_CONTROL.MAX_DEVICES caps the active phones of a customer (NULL = no limit).
-- The Gateway's Oracle login needs SELECT/INSERT/UPDATE on these tables (it already has them if it is CLASSICNEW itself).
ALTER SESSION SET CURRENT_SCHEMA = CLASSICNEW;

DECLARE
  n NUMBER;
  PROCEDURE add_col(p_tab VARCHAR2, p_col VARCHAR2, p_def VARCHAR2) IS
    c NUMBER;
  BEGIN
    SELECT COUNT(*) INTO c FROM user_tab_columns WHERE table_name = p_tab AND column_name = p_col;
    IF c = 0 THEN EXECUTE IMMEDIATE 'ALTER TABLE ' || p_tab || ' ADD (' || p_col || ' ' || p_def || ')'; END IF;
  END;
BEGIN
  add_col('MOBILE_CONTROL', 'MAX_DEVICES', 'NUMBER(4)');

  SELECT COUNT(*) INTO n FROM user_tables WHERE table_name = 'MOBILE_DEVICE';
  IF n = 0 THEN
    EXECUTE IMMEDIATE 'CREATE TABLE MOBILE_DEVICE (DEVICE_KEY VARCHAR2(60) NOT NULL, CONSTRAINT PK_MOBILE_DEVICE PRIMARY KEY (DEVICE_KEY))';
  END IF;
  add_col('MOBILE_DEVICE', 'DEVICE_ID',    'VARCHAR2(60)');     -- as the phone sent it; DEVICE_KEY = upper-case letters and digits only
  add_col('MOBILE_DEVICE', 'CTRL_ID',      'NUMBER(10)');
  add_col('MOBILE_DEVICE', 'USER_ID',      'VARCHAR2(30)');     -- ERP user the code was issued for (optional)
  add_col('MOBILE_DEVICE', 'SECRET_HASH',  'VARCHAR2(100)');    -- SHA-256 of the device secret the phone keeps
  add_col('MOBILE_DEVICE', 'STATUS',       'CHAR(1) DEFAULT ''A''');   -- A active, B blocked
  add_col('MOBILE_DEVICE', 'RESET_EPOCH',  'NUMBER(6) DEFAULT 0');
  add_col('MOBILE_DEVICE', 'ACTIVATED_ON', 'DATE');
  add_col('MOBILE_DEVICE', 'LAST_RENEWED', 'DATE');
  add_col('MOBILE_DEVICE', 'FIRST_IP',     'VARCHAR2(60)');

  SELECT COUNT(*) INTO n FROM user_tables WHERE table_name = 'MOBILE_ACTIVATION';
  IF n = 0 THEN
    EXECUTE IMMEDIATE 'CREATE TABLE MOBILE_ACTIVATION (ACT_ID NUMBER(12) NOT NULL, CONSTRAINT PK_MOBILE_ACTIVATION PRIMARY KEY (ACT_ID))';
  END IF;
  add_col('MOBILE_ACTIVATION', 'CODE_HASH',   'VARCHAR2(100)');
  add_col('MOBILE_ACTIVATION', 'CTRL_ID',     'NUMBER(10)');
  add_col('MOBILE_ACTIVATION', 'USER_ID',     'VARCHAR2(30)');
  add_col('MOBILE_ACTIVATION', 'EXPIRES',     'DATE');
  add_col('MOBILE_ACTIVATION', 'USED_ON',     'DATE');
  add_col('MOBILE_ACTIVATION', 'USED_DEVICE', 'VARCHAR2(60)');
  add_col('MOBILE_ACTIVATION', 'CREATED_BY',  'VARCHAR2(60)');
  add_col('MOBILE_ACTIVATION', 'CREATED_ON',  'DATE');

  SELECT COUNT(*) INTO n FROM user_tables WHERE table_name = 'MOBILE_AUDIT';
  IF n = 0 THEN
    EXECUTE IMMEDIATE 'CREATE TABLE MOBILE_AUDIT (AUD_ID NUMBER(12) NOT NULL, CONSTRAINT PK_MOBILE_AUDIT PRIMARY KEY (AUD_ID))';
  END IF;
  add_col('MOBILE_AUDIT', 'EVENT_TIME', 'TIMESTAMP DEFAULT SYSTIMESTAMP');
  add_col('MOBILE_AUDIT', 'EVENT',      'VARCHAR2(30)');
  add_col('MOBILE_AUDIT', 'CTRL_ID',    'NUMBER(10)');
  add_col('MOBILE_AUDIT', 'DEVICE_KEY', 'VARCHAR2(60)');
  add_col('MOBILE_AUDIT', 'IP',         'VARCHAR2(60)');
  add_col('MOBILE_AUDIT', 'RESULT',     'VARCHAR2(20)');
  add_col('MOBILE_AUDIT', 'DETAIL',     'VARCHAR2(200)');
END;
/

DECLARE
  n NUMBER;
  PROCEDURE add_seq(p_name VARCHAR2) IS
    c NUMBER;
  BEGIN
    SELECT COUNT(*) INTO c FROM user_sequences WHERE sequence_name = p_name;
    IF c = 0 THEN EXECUTE IMMEDIATE 'CREATE SEQUENCE ' || p_name || ' START WITH 1 INCREMENT BY 1'; END IF;
  END;
BEGIN
  add_seq('SEQ_MOBILE_ACTIVATION');
  add_seq('SEQ_MOBILE_AUDIT');
  SELECT COUNT(*) INTO n FROM user_constraints WHERE constraint_name = 'CK_MOBDEV_STATUS';
  IF n = 0 THEN EXECUTE IMMEDIATE q'[ALTER TABLE MOBILE_DEVICE ADD CONSTRAINT CK_MOBDEV_STATUS CHECK (STATUS IN ('A','B'))]'; END IF;
  SELECT COUNT(*) INTO n FROM user_indexes WHERE index_name = 'UX_MOBACT_CODE';
  IF n = 0 THEN EXECUTE IMMEDIATE 'CREATE UNIQUE INDEX UX_MOBACT_CODE ON MOBILE_ACTIVATION (CODE_HASH)'; END IF;
  SELECT COUNT(*) INTO n FROM user_indexes WHERE index_name = 'IX_MOBDEV_CTRL';
  IF n = 0 THEN EXECUTE IMMEDIATE 'CREATE INDEX IX_MOBDEV_CTRL ON MOBILE_DEVICE (CTRL_ID)'; END IF;
  SELECT COUNT(*) INTO n FROM user_indexes WHERE index_name = 'IX_MOBAUD_TIME';
  IF n = 0 THEN EXECUTE IMMEDIATE 'CREATE INDEX IX_MOBAUD_TIME ON MOBILE_AUDIT (EVENT_TIME)'; END IF;
END;
/

-- Mobile app: adds ONLY the tables / fields that are missing on a client database. Decided for Dewan on JAyashri, 15-Dec-2026.
-- Connected as CLASSICNEW, with Run Script (F5). Run it BEFORE SQL files 1 to 7; it does not replace them.
--   First run : c_apply = 'N' (as delivered) = PREVIEW, only lists what it would change. Nothing is changed.
--   Second run: c_apply = 'Y' = does it. Each change is committed by Oracle at once and cannot be rolled back: take a backup first, and run it
--               when nobody is working (a table in use gives ORA-00054: just run the script again later, it continues where it stopped).
-- It never drops, shortens, renames or empties anything, and never changes existing rows. Safe to run again.
-- What it handles:
--   CLASSICNEW.IMPORT_EYE            attendance from the phones: created when it does not exist, else only its missing fields are added
--   CLASSICNEW.USER_JAG.PHONE_ID     64+ characters (encrypted Phone ID)
--   <company>.M_MACHINE.PHONE_ID     64+ characters, in the company schema named below only
-- Not changed, only reported: other ERP tables, the face tables (ClassicERPMobileAPI\sql\face_recognition_tables.sql, only if face recognition is used)
--   and MOBILE_MASTER_CONFIG (SQL file 1 creates it).
-- Ask first whether any ERP program inserts into IMPORT_EYE, USER_JAG or M_MACHINE without naming the fields, or copies them with SELECT *
-- (year end): such a statement fails when a field is added.
SET SERVEROUTPUT ON
ALTER SESSION SET DDL_LOCK_TIMEOUT = 20;

DECLARE
  c_apply   CONSTANT VARCHAR2(1)  := 'N';                     -- 'N' = preview, 'Y' = make the changes
  c_company CONSTANT VARCHAR2(30) := 'PAY_DEWAN_NOR2027';     -- the company schema of the phones
  c_home    CONSTANT VARCHAR2(30) := 'CLASSICNEW';

  TYPE t_cols IS TABLE OF VARCHAR2(60);
  -- every field API 2 writes (the list is taken from its code, ImportEyeParser.cs)
  eye t_cols := t_cols(
    'LOCA VARCHAR2(10)', 'UNIT VARCHAR2(20)', 'RECTYPE VARCHAR2(2)', 'TRANSDATE DATE', 'TEAESTATE VARCHAR2(10)',
    'DIVISION VARCHAR2(10)', 'DEK VARCHAR2(10)', 'SARD_CODE VARCHAR2(4)', 'EMP_DIV VARCHAR2(4)', 'ECODE VARCHAR2(10)',
    'NAME VARCHAR2(50)', 'PFNO VARCHAR2(15)', 'JCODE VARCHAR2(7)', 'TYPE VARCHAR2(1)', 'SUBCODE VARCHAR2(2)',
    'ATTENDANCE VARCHAR2(2)', 'HAZIRA_CODE VARCHAR2(2)', 'OPTRCODE VARCHAR2(5)', 'MCID VARCHAR2(15)', 'T NUMBER(6,0)',
    'LEAF VARCHAR2(1)', 'PTYPE VARCHAR2(1)', 'ENTRY VARCHAR2(1)', 'H NUMBER(3,0)', 'DIV1 VARCHAR2(4)', 'SEC1 VARCHAR2(10)',
    'NETTWT1 NUMBER(12,2)', 'NETTWT1_AC NUMBER(12,2)', 'GRWT1 NUMBER(12,2)', 'TIME1 VARCHAR2(10)', 'TIKA1 VARCHAR2(1)',
    'TM VARCHAR2(1)', 'H2 NUMBER(3,0)', 'DIV2 VARCHAR2(4)', 'SEC2 VARCHAR2(10)', 'NETTWT2 NUMBER(12,2)', 'NETTWT2_AC NUMBER(12,2)',
    'GRWT2 NUMBER(12,2)', 'TIME2 VARCHAR2(5)', 'TIKA2 VARCHAR2(1)', 'TM2 VARCHAR2(1)', 'H3 NUMBER(3,0)', 'DIV3 VARCHAR2(4)',
    'SEC3 VARCHAR2(10)', 'NETTWT3 NUMBER(12,2)', 'NETTWT3_AC NUMBER(12,2)', 'GRWT3 NUMBER(12,2)', 'TIME3 VARCHAR2(5)',
    'TIKA3 VARCHAR2(1)', 'TM3 VARCHAR2(1)', 'DIV4 VARCHAR2(4)', 'SEC4 VARCHAR2(7)', 'NETTWT4 NUMBER(12,2)', 'NETTWT4_AC NUMBER(12,2)',
    'GRWT4 NUMBER(12,2)', 'TIME4 VARCHAR2(5)', 'TIKA4 VARCHAR2(1)', 'TOTALNETT NUMBER(12,2)', 'TOTALGRWT NUMBER(12,2)',
    'TASK NUMBER(12,2)', 'NIRIKH NUMBER(12,2)', 'STARTTIME VARCHAR2(5)', 'ENDTIME VARCHAR2(5)', 'RATE NUMBER(12,2)',
    'TUOM VARCHAR2(4)', 'CASH VARCHAR2(1)', 'OT_HRS NUMBER(5,2)', 'APP_RECORD_ID VARCHAR2(40)', 'U_NAMENEW VARCHAR2(10)',
    'U_ENTDTNEW DATE', 'DTAG VARCHAR2(1)', 'O_USERNEW VARCHAR2(40)', 'T_IDNEW VARCHAR2(40)', 'U_ENTDT DATE', 'U_NAME VARCHAR2(10)',
    'O_USER VARCHAR2(40)', 'T_ID VARCHAR2(40)', 'PHONE_ID VARCHAR2(60)', 'APP_USER VARCHAR2(30)', 'RECEIVED_DT DATE');

  n        NUMBER;
  len      NUMBER;
  need     NUMBER;
  changes  NUMBER := 0;
  failures NUMBER := 0;
  fld      VARCHAR2(30);
  cr       VARCHAR2(32767);

  PROCEDURE ddl(p_sql VARCHAR2) IS
  BEGIN
    changes := changes + 1;
    IF c_apply = 'Y' THEN
      EXECUTE IMMEDIATE p_sql;
      DBMS_OUTPUT.PUT_LINE('DONE      ' || SUBSTR(p_sql, 1, 200));
    ELSE
      DBMS_OUTPUT.PUT_LINE('WOULD RUN ' || SUBSTR(p_sql, 1, 200));
    END IF;
  EXCEPTION WHEN OTHERS THEN
    failures := failures + 1;
    DBMS_OUTPUT.PUT_LINE('FAILED    ' || SUBSTR(p_sql, 1, 200));
    DBMS_OUTPUT.PUT_LINE('          ' || SQLERRM);
  END;

  FUNCTION has_table(p_owner VARCHAR2, p_table VARCHAR2) RETURN BOOLEAN IS
    c NUMBER;
  BEGIN
    SELECT COUNT(*) INTO c FROM all_tables WHERE owner = p_owner AND table_name = p_table;
    RETURN c > 0;
  END;

  -- length of a field, -1 = the field does not exist
  FUNCTION field_len(p_owner VARCHAR2, p_table VARCHAR2, p_col VARCHAR2) RETURN NUMBER IS
    l NUMBER;
  BEGIN
    SELECT NVL(MAX(data_length), -1) INTO l FROM all_tab_columns WHERE owner = p_owner AND table_name = p_table AND column_name = p_col;
    RETURN l;
  END;

  -- PHONE_ID must hold the encrypted Phone ID (64 characters)
  PROCEDURE phone_id(p_owner VARCHAR2, p_table VARCHAR2) IS
    l NUMBER;
  BEGIN
    IF NOT has_table(p_owner, p_table) THEN
      DBMS_OUTPUT.PUT_LINE('PROBLEM   ' || p_owner || '.' || p_table || ' does not exist (or this login cannot see it)');
      RETURN;
    END IF;
    l := field_len(p_owner, p_table, 'PHONE_ID');
    IF l = -1 THEN
      ddl('ALTER TABLE ' || p_owner || '.' || p_table || ' ADD (PHONE_ID VARCHAR2(100))');
    ELSIF l < 64 THEN
      ddl('ALTER TABLE ' || p_owner || '.' || p_table || ' MODIFY (PHONE_ID VARCHAR2(100))');
    ELSE
      DBMS_OUTPUT.PUT_LINE('OK        ' || p_owner || '.' || p_table || '.PHONE_ID');
    END IF;
  END;
BEGIN
  DBMS_OUTPUT.PUT_LINE(CASE WHEN c_apply = 'Y' THEN '=== CHANGES ARE MADE ===' ELSE '=== PREVIEW: nothing is changed ===' END);

  -- 1. IMPORT_EYE
  IF has_table(c_home, 'IMPORT_EYE') THEN
    FOR i IN 1 .. eye.COUNT LOOP
      fld := REGEXP_SUBSTR(eye(i), '^[^ ]+');
      len := field_len(c_home, 'IMPORT_EYE', fld);
      IF len = -1 THEN
        ddl('ALTER TABLE ' || c_home || '.IMPORT_EYE ADD (' || eye(i) || ')');
        -- the arrival time is filled for new rows only; old rows stay blank
        IF fld = 'RECEIVED_DT' THEN ddl('ALTER TABLE ' || c_home || '.IMPORT_EYE MODIFY (RECEIVED_DT DEFAULT SYSDATE)'); END IF;
      ELSIF eye(i) LIKE '% VARCHAR2(%' THEN
        need := TO_NUMBER(REGEXP_SUBSTR(eye(i), '\((\d+)\)', 1, 1, NULL, 1));
        IF len < need THEN DBMS_OUTPUT.PUT_LINE('CHECK     IMPORT_EYE.' || fld || ' holds ' || len || ' characters, the app may send ' || need); END IF;
      END IF;
    END LOOP;
    -- a copied table has RECEIVED_DT without its default: the arrival time would stay blank
    SELECT COUNT(*) INTO n FROM all_tab_columns WHERE owner = c_home AND table_name = 'IMPORT_EYE' AND column_name = 'RECEIVED_DT' AND default_length IS NULL;
    IF n > 0 THEN ddl('ALTER TABLE ' || c_home || '.IMPORT_EYE MODIFY (RECEIVED_DT DEFAULT SYSDATE)'); END IF;
    IF field_len(c_home, 'IMPORT_EYE', 'ID') = -1 THEN
      ddl('ALTER TABLE ' || c_home || '.IMPORT_EYE ADD (ID NUMBER GENERATED BY DEFAULT AS IDENTITY)');
    ELSE
      -- API 2 does not send an ID: the table must fill it (identity, default or trigger)
      SELECT COUNT(*) INTO n FROM all_tab_columns
       WHERE owner = c_home AND table_name = 'IMPORT_EYE' AND column_name = 'ID' AND (identity_column = 'YES' OR default_length IS NOT NULL);
      IF n = 0 THEN
        SELECT COUNT(*) INTO n FROM all_triggers
         WHERE table_owner = c_home AND table_name = 'IMPORT_EYE' AND status = 'ENABLED' AND triggering_event LIKE '%INSERT%';
      END IF;
      IF n = 0 THEN DBMS_OUTPUT.PUT_LINE('PROBLEM   IMPORT_EYE.ID is not filled by the table (no identity, default or insert trigger)'); END IF;
    END IF;
  ELSE
    SELECT COUNT(*) INTO n FROM all_objects WHERE object_name = 'IMPORT_EYE' AND object_type IN ('TABLE', 'VIEW', 'SYNONYM');
    IF n > 0 THEN
      DBMS_OUTPUT.PUT_LINE('PROBLEM   IMPORT_EYE is not a table of ' || c_home || ' but exists elsewhere (see the list below): not created. Send this output.');
      FOR o IN (SELECT owner, object_type FROM all_objects WHERE object_name = 'IMPORT_EYE' ORDER BY owner) LOOP
        DBMS_OUTPUT.PUT_LINE('            ' || o.owner || '.IMPORT_EYE (' || o.object_type || ')');
      END LOOP;
    ELSE
      cr := 'CREATE TABLE ' || c_home || '.IMPORT_EYE (ID NUMBER GENERATED BY DEFAULT AS IDENTITY';
      FOR i IN 1 .. eye.COUNT LOOP
        cr := cr || ', ' || eye(i) || CASE WHEN eye(i) LIKE 'RECEIVED_DT %' THEN ' DEFAULT SYSDATE' END;
      END LOOP;
      ddl(cr || ', CONSTRAINT PK_IMPORT_EYE PRIMARY KEY (ID))');
      ddl('CREATE INDEX ' || c_home || '.IX_IMPORT_EYE_MOBILE ON ' || c_home || '.IMPORT_EYE (TRANSDATE, ECODE)');
    END IF;
  END IF;

  -- 2. the encrypted Phone ID
  phone_id(c_home, 'USER_JAG');
  phone_id(c_company, 'M_MACHINE');

  DBMS_OUTPUT.PUT_LINE('---');
  DBMS_OUTPUT.PUT_LINE(changes || CASE WHEN c_apply = 'Y' THEN ' change(s), ' || failures || ' failed' ELSE ' change(s) would be made' END);
END;
/

-- Status afterwards: everything the mobile app needs, problems first
WITH NEED AS (
  SELECT REGEXP_SUBSTR(COLUMN_VALUE, '[^.]+', 1, 1) OWN, REGEXP_SUBSTR(COLUMN_VALUE, '[^.]+', 1, 2) TAB,
         REGEXP_SUBSTR(COLUMN_VALUE, '[^.]+', 1, 3) COL, TO_NUMBER(REGEXP_SUBSTR(COLUMN_VALUE, '[^.]+', 1, 4)) LEN
    FROM TABLE(SYS.ODCIVARCHAR2LIST(
      'CLASSICNEW.MOBILE_MASTER_CONFIG.OPTIONS.1', 'CLASSICNEW.USER_JAG.USER_ORA.1', 'CLASSICNEW.USER_JAG.USER_ROLE.1',
      'CLASSICNEW.USER_JAG.ACCESS_STR.1', 'CLASSICNEW.USER_JAG.PHONE_ID.64', 'CLASSICNEW.USER_SCHEMA_LINK.USER_ORA.1',
      'CLASSICNEW.USER_SCHEMA_LINK.MODULE_CODE.1', 'CLASSICNEW.USER_SCHEMA_LINK.LOCA.1', 'CLASSICNEW.USER_SCHEMA_LINK.UNIT.1',
      'CLASSICNEW.IMPORT_EYE.ID.1', 'CLASSICNEW.IMPORT_EYE.LOCA.1', 'CLASSICNEW.IMPORT_EYE.APP_RECORD_ID.1', 'CLASSICNEW.IMPORT_EYE.HAZIRA_CODE.1',
      'CLASSICNEW.IMPORT_EYE.PHONE_ID.1', 'CLASSICNEW.IMPORT_EYE.APP_USER.1', 'CLASSICNEW.IMPORT_EYE.RECEIVED_DT.1',
      'PAY_DEWAN_NOR2027.M_MACHINE.PHONE_ID.64', 'PAY_DEWAN_NOR2027.M_MACHINE.CODE.1', 'PAY_DEWAN_NOR2027.M_MACHINE.MAC_DESC.1',
      'PAY_DEWAN_NOR2027.M_EMPL.KMCD.1', 'PAY_DEWAN_NOR2027.M_EMPL.EMPCD_FACE_ID.1',
      'PAY_DEWAN_NOR2027.M_EMPL_FACE_CONSENT.EVENT_ID.1', 'PAY_DEWAN_NOR2027.M_EMPL_FACERECOGNITION.FACE_ID.1')))
SELECT N.OWN, N.TAB, N.COL, C.DATA_TYPE, C.DATA_LENGTH,
       CASE WHEN NOT EXISTS (SELECT 1 FROM ALL_TAB_COLUMNS T WHERE T.OWNER = N.OWN AND T.TABLE_NAME = N.TAB) THEN 'TABLE MISSING'
            WHEN C.COLUMN_NAME IS NULL THEN 'FIELD MISSING'
            WHEN C.DATA_LENGTH < N.LEN THEN 'TOO SHORT, NEEDS ' || N.LEN ELSE 'OK' END AS STATUS
  FROM NEED N LEFT JOIN ALL_TAB_COLUMNS C ON C.OWNER = N.OWN AND C.TABLE_NAME = N.TAB AND C.COLUMN_NAME = N.COL
 ORDER BY CASE WHEN C.COLUMN_NAME IS NOT NULL AND C.DATA_LENGTH >= N.LEN THEN 1 ELSE 0 END, 1, 2, 3;

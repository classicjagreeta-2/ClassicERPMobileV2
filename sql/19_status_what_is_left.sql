-- WHAT IS LEFT? Shows DONE / LEFT for every mobile SQL file on this database. READ ONLY: changes nothing, run it as often as you like.
-- Connected as CLASSICNEW, with Run Script (F5); read the result in Script Output. Run it before you start and after every file.
-- It sees your own uncommitted changes as DONE: for a true answer COMMIT first, or run it from a new connection.
SET SERVEROUTPUT ON
DECLARE
  c_company CONSTANT VARCHAR2(30) := 'PAY_DEWAN_NOR2027';   -- the company schema of the phones
  c_home    CONSTANT VARCHAR2(30) := 'CLASSICNEW';
  n_left    NUMBER := 0;
  n         NUMBER;

  PROCEDURE show(p_file VARCHAR2, p_done BOOLEAN, p_what VARCHAR2) IS
  BEGIN
    IF NOT NVL(p_done, FALSE) THEN n_left := n_left + 1; END IF;
    DBMS_OUTPUT.PUT_LINE(CASE WHEN p_done THEN 'DONE  ' ELSE 'LEFT  ' END || RPAD(p_file, 10) || p_what);
  END;

  -- length of a field, -1 = missing
  FUNCTION len(p_owner VARCHAR2, p_table VARCHAR2, p_col VARCHAR2) RETURN NUMBER IS
    l NUMBER;
  BEGIN
    SELECT NVL(MAX(data_length), -1) INTO l FROM all_tab_columns WHERE owner = p_owner AND table_name = p_table AND column_name = p_col;
    RETURN l;
  END;

  -- number of rows, -1 = the table does not exist or cannot be read
  FUNCTION cnt(p_sql VARCHAR2) RETURN NUMBER IS
    c NUMBER;
  BEGIN
    EXECUTE IMMEDIATE p_sql INTO c;
    RETURN c;
  EXCEPTION WHEN OTHERS THEN RETURN -1;
  END;

  -- default VB rows of the mobile setup that meet a condition
  FUNCTION cfg(p_cond VARCHAR2) RETURN NUMBER IS
  BEGIN
    RETURN cnt('SELECT COUNT(*) FROM ' || c_home || '.MOBILE_MASTER_CONFIG WHERE APP_MODE = ''VB'' AND CTRL_ID IS NULL AND ' || p_cond);
  END;
BEGIN
  DBMS_OUTPUT.PUT_LINE('Database: ' || SYS_CONTEXT('USERENV', 'DB_NAME') || '   user: ' || USER || '   ' || TO_CHAR(SYSDATE, 'DD-MM-YYYY HH24:MI'));
  DBMS_OUTPUT.PUT_LINE('--------------------------------------------------------------------------');
  n := cnt('SELECT COUNT(*) FROM ' || c_company || '.M_EMPL WHERE UPPER(TRIM(ACTIVE_TAG)) = ''Y''');
  show('DATA', n > 0, 'active employees in ' || c_company || ': ' || n || CASE WHEN n <= 0 THEN '  <- STOP: solve this before any other file' END);
  n := cnt('SELECT COUNT(*) FROM ' || c_company || '.M_DVSN');
  show('DATA', n > 0, 'divisions in ' || c_company || ': ' || n);

  show('File 0', len(c_home, 'IMPORT_EYE', 'ID') > 0 AND len(c_home, 'IMPORT_EYE', 'LOCA') > 0 AND len(c_home, 'IMPORT_EYE', 'APP_RECORD_ID') > 0
                 AND len(c_home, 'IMPORT_EYE', 'HAZIRA_CODE') > 0 AND len(c_home, 'IMPORT_EYE', 'RECEIVED_DT') > 0, 'IMPORT_EYE exists with the mobile fields');
  show('File 0', len(c_company, 'M_MACHINE', 'PHONE_ID') >= 64, 'M_MACHINE.PHONE_ID holds 64 characters (now ' || len(c_company, 'M_MACHINE', 'PHONE_ID') || ', -1 = missing)');
  show('File 1', cfg('1 = 1') >= 15, 'MOBILE_MASTER_CONFIG filled (VB rows: ' || cfg('1 = 1') || ', -1 = no table)');
  show('File 2', len(c_home, 'IMPORT_EYE', 'UNIT') >= 20, 'IMPORT_EYE.UNIT holds 20 characters');
  show('File 3', cfg('ITEM_KEY IN (''tea-estate'',''division'',''dek'',''section'',''employee'',''import-eye'') AND UNIT_FILTER = ''Y''') = 6, 'LOCA filter on (run again after every run of file 1)');
  show('File 4', cfg('ITEM_KEY = ''machine'' AND OP_TYPE = ''CONTROL'' AND ACTIVE = ''Y''') = 1, 'machine check on');
  show('File 5', len(c_home, 'USER_JAG', 'PHONE_ID') >= 64 AND cfg('ITEM_KEY = ''user-login'' AND ACTIVE = ''Y'' AND OPTIONS LIKE ''%PhoneColumn=PHONE_ID%''') = 1, 'phone login on');
  show('File 6', cfg('ITEM_KEY = ''control'' AND OPTIONS LIKE ''%CompanyColumn=%''') = 1, 'WAGES_CONTROL / MAIN_UNIT on (needs COMMIT)');
  show('File 7', cfg('ITEM_KEY IN (''tea-estate'',''division'',''dek'',''section'',''employee'',''moisture'',''face-consent'',''face-recognition'',''import-eye'') AND OPTIONS LIKE ''%Locas=%''') = 9, 'Dewan: all estates on (needs COMMIT)');
  -- optional: wanted only where one ERP user uses several phones; not counted as LEFT
  DBMS_OUTPUT.PUT_LINE(CASE WHEN cfg('ITEM_KEY = ''user-login'' AND OPTIONS LIKE ''%PhoneCheck=Machine%''') = 1 THEN 'DONE  ' ELSE 'OPT.  ' END || RPAD('File 8', 10) || 'one user on several phones (optional; phones checked in M_MACHINE only)');
  n := cnt('SELECT COUNT(*) FROM ' || c_company || '.M_MACHINE WHERE LENGTH(TRIM(PHONE_ID)) = 64');
  show('PHONE', n > 0, 'phones put on a machine with Classic Staff Master: ' || n);
  DBMS_OUTPUT.PUT_LINE('--------------------------------------------------------------------------');
  DBMS_OUTPUT.PUT_LINE(CASE WHEN n_left = 0 THEN 'NOTHING LEFT on this database.' ELSE n_left || ' item(s) LEFT. Start with the first one from the top.' END);
END;
/

-- One ERP user on SEVERAL phones, held in USER_JAG.PHONE_ID itself (agreed 22-Dec-2026). No new table, no new column, no machine needed.
-- Run on the CLIENT database, connected as CLASSICNEW (or the schema that owns USER_JAG), with Run Script (F5). Idempotent: safe to run again.
-- PHONE_ID then holds the user's encrypted Phone IDs (64 characters each) separated by commas. A single value (the old form) is a list of one,
-- so existing registrations keep working. API 2 (22-Dec-2026 or later) finds the phone anywhere in the list, on every call.
-- Classic Staff Master > Register at client now ADDS the phone to the user's list (the user's other phones stay) and Remove takes only that
-- phone off. A phone still belongs to one user: registering it for another user takes it off the first.
-- This script only widens the column: 1000 characters = 15 phones per user.
-- Not for companies that use PhoneCheck=Machine (sql\20): there USER_JAG.PHONE_ID is not looked at.
SET SERVEROUTPUT ON
ALTER SESSION SET CURRENT_SCHEMA = CLASSICNEW;

DECLARE
  t VARCHAR2(30); l NUMBER;
BEGIN
  SELECT data_type, char_length INTO t, l FROM user_tab_columns WHERE table_name = 'USER_JAG' AND column_name = 'PHONE_ID';
  IF t NOT IN ('VARCHAR2', 'NVARCHAR2') THEN
    RAISE_APPLICATION_ERROR(-20001, 'USER_JAG.PHONE_ID is ' || t || ': change it to VARCHAR2(1000) by hand (CHAR pads the value with spaces).');
  END IF;
  IF l < 1000 THEN
    EXECUTE IMMEDIATE 'ALTER TABLE USER_JAG MODIFY (PHONE_ID VARCHAR2(1000))';
    DBMS_OUTPUT.PUT_LINE('USER_JAG.PHONE_ID widened from ' || l || ' to 1000.');
  ELSE
    DBMS_OUTPUT.PUT_LINE('USER_JAG.PHONE_ID already holds ' || l || ' characters.');
  END IF;
END;
/

-- check
SELECT COLUMN_NAME, DATA_TYPE, CHAR_LENGTH FROM USER_TAB_COLUMNS WHERE TABLE_NAME = 'USER_JAG' AND COLUMN_NAME = 'PHONE_ID';

-- MOBILE_CONTROL no longer keeps a database login: API 2 connects to the client database with the login in its own settings
-- (DataApi__DbService / DataApi__DbUser / DataApi__DbPassword), and MobileKeyManager asks for the login when it opens a client database.
-- Drops DB_USER, DB_PASSWORD_ENC and DB_HOST. Run it only after API 1 and MobileKeyManager are updated to a build without these columns
-- (an older build selects them and would fail). Idempotent: a column that is already gone is skipped.
-- Gateway__DbPasswordKey on API 1 is no longer read and can be removed from its environment.
ALTER SESSION SET CURRENT_SCHEMA = CLASSICNEW;

DECLARE
  PROCEDURE drop_col(p_col VARCHAR2) IS
    c NUMBER;
  BEGIN
    SELECT COUNT(*) INTO c FROM user_tab_columns WHERE table_name = 'MOBILE_CONTROL' AND column_name = p_col;
    IF c = 1 THEN EXECUTE IMMEDIATE 'ALTER TABLE MOBILE_CONTROL DROP COLUMN ' || p_col; END IF;
  END;
BEGIN
  drop_col('DB_USER');
  drop_col('DB_PASSWORD_ENC');
  drop_col('DB_HOST');
END;
/

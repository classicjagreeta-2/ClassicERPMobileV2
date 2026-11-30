-- API 2 key: each API 2 server has its own key (DataApi__ApiKey in its start script / web.config). API 1 sends it to the app in
-- appConfig.api2.apiKey; the app sends it to POST /mobile/v1/auth/token to get API 2's access token.
-- 1. adds MOBILE_CONTROL.API2_KEY (safe to run more than once; older API 1 builds ignore the column)
-- 2. stores the key for the companies served by one API 2 server - put that server's DataApi__ApiKey in place of <API 2 key>
ALTER SESSION SET CURRENT_SCHEMA = CLASSICNEW;

DECLARE
  n NUMBER;
BEGIN
  SELECT COUNT(*) INTO n FROM USER_TAB_COLUMNS WHERE TABLE_NAME = 'MOBILE_CONTROL' AND COLUMN_NAME = 'API2_KEY';
  IF n = 0 THEN
    EXECUTE IMMEDIATE 'ALTER TABLE MOBILE_CONTROL ADD (API2_KEY VARCHAR2(100))';
  END IF;
END;
/

-- example: every company whose API 2 is 103.234.116.64:94
-- UPDATE MOBILE_CONTROL SET API2_KEY = '<API 2 key>' WHERE TRIM(IP_ADDRESS) = '103.234.116.64' AND HOSTED_PORT = 94;
-- COMMIT;

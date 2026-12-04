-- CLASSICDEV only: lets the Classic Hazira Lab phone 5555 0852 C3E7 C420 sign in for JSTADMIN (MOBILE_CONTROL CTRL_ID 5,
-- LOCA JST / UNIT DEWN, schema PAY_BOUGHTLEAF2027).
-- API 2's machine check looks the phone up in M_MACHINE.PHONE_ID for the company's LOCA + UNIT. M_MACHINE had no PHONE_ID
-- column and no machine for LOCA JST (the DEWN machines are under BSP), so API 2 could never let this phone in.

-- 1. the device column API 2 reads ('machine' item: COLUMN_LIST = PHONE_ID,CODE,MAC_DESC). M_MACHINET (history, filled by
--    trigger BFRUPDDEL_M_MACHINE with an explicit column list) gets it too so the two tables stay alike.
ALTER TABLE PAY_BOUGHTLEAF2027.M_MACHINE ADD PHONE_ID VARCHAR2(60);
ALTER TABLE PAY_BOUGHTLEAF2027.M_MACHINET ADD PHONE_ID VARCHAR2(60);

-- 2. a JST / DEWN machine for the phone. ID comes from trigger M_MACHINE_BIR (M_MACHINE_SEQ). GLOCA / PTYPE / SCHEMA_TYPE
--    copied from the existing Dewan machines (BSP / DEWN). Key = LOCA + CODE + PTYPE.
INSERT INTO PAY_BOUGHTLEAF2027.M_MACHINE (ID, LOCA, UNIT, GLOCA, CODE, MAC_DESC, TAG, PTYPE, SCHEMA_TYPE, U_NAME, U_ENTDT, O_USER, T_ID, PHONE_ID)
VALUES (0, 'JST', 'DEWN', 'G00007', 'MOB001', 'MOBILE 5555-C420', 'E', 'W', 'N1', 'JSTADMIN', SYSDATE, 'MOBILE', 'MOBILE', '5555 0852 C3E7 C420');

-- 3. API 2 runs on port 94 (93 is API 1). The row sent the phone back to API 1, which has no /mobile/v1/auth/token.
UPDATE CLASSICNEW.MOBILE_CONTROL SET HOSTED_PORT = 94 WHERE CTRL_ID = 5 AND HOSTED_PORT = 93;

COMMIT;

-- check: the same lookup API 2 makes; must return MOB001
SELECT TRIM(CODE) CODE, TRIM(MAC_DESC) NAME FROM PAY_BOUGHTLEAF2027.M_MACHINE
 WHERE UPPER(REPLACE(REPLACE(REPLACE(TRIM(PHONE_ID), ' ', ''), '-', ''), ':', '')) = '55550852C3E7C420' AND LOCA = 'JST' AND UNIT = 'DEWN';
SELECT CTRL_ID, USER_ID, LOCA, UNIT, IP_ADDRESS, HOSTED_PORT, PHONE_ID, STATUS FROM CLASSICNEW.MOBILE_CONTROL WHERE CTRL_ID = 5;

-- undo:
--   DELETE FROM PAY_BOUGHTLEAF2027.M_MACHINE WHERE LOCA = 'JST' AND CODE = 'MOB001' AND PTYPE = 'W';
--   UPDATE CLASSICNEW.MOBILE_CONTROL SET HOSTED_PORT = 93 WHERE CTRL_ID = 5;
--   COMMIT;
--   (ALTER TABLE ... DROP COLUMN PHONE_ID on both tables only if nothing else uses it)

-- Machine check: API 2 lets a phone in (POST /mobile/v1/auth/token) only if its device id is in the customer's machine master.
--   ERP customers : M_MACHINE in the company schema - PHONE_ID = device id, CODE = machine code, MAC_DESC = name.
--   Non-ERP       : point TABLE_NAME / COLUMN_LIST at the standard MOBILE_MACHINE table instead (same idea, same columns order).
-- COLUMN_LIST order: device column, machine code column, name column.
-- UNIT_FILTER = 'Y': MVC companies by LOCA + UNIT, VB companies by LOCA (where the table has the column).
-- OP_TYPE CONTROL: never sent to phones as a master, so the device list cannot be downloaded.
-- Needs API 2 built on or after 30 Nov 2026 (older builds ignore this item). Undo: ACTIVE = 'N'.
-- The office registers each phone: put its device id (the app shows it, and API 2 returns it in the 403 reply) into PHONE_ID of the
-- machine row for that LOCA / UNIT, e.g.
--   UPDATE <schema>.M_MACHINE SET PHONE_ID = 'E10F 575B DB09 7DEA' WHERE LOCA = 'BTE' AND CODE = '<machine code>';
-- From 09-Dec-2026 PHONE_ID holds the phone ENCRYPTED (the same value as USER_JAG.PHONE_ID, written by Classic Staff Master >
-- Register at client > Put phone on machine; SQL in sql\15_client_phone_login.sql). A plain value like the one above is then no longer
-- accepted unless the machine item has OPTIONS PhoneFormat=Plain.
ALTER SESSION SET CURRENT_SCHEMA = CLASSICNEW;

UPDATE MOBILE_MASTER_CONFIG
   SET OP_TYPE = 'CONTROL', COLUMN_LIST = 'PHONE_ID,CODE,MAC_DESC', UNIT_FILTER = 'Y', DOC_YEAR_FILTER = 'N', ACTIVE = 'Y',
       DESCRIPTION = 'Machine master: registered phones', REMARKS = 'Phone must be in M_MACHINE.PHONE_ID for the company LOCA (+UNIT in MVC)'
 WHERE ITEM_KEY = 'machine' AND CTRL_ID IS NULL;
COMMIT;

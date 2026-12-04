-- API 2 must not read USER_JAG: switch off the 'user-login', 'device-check' and 'user-schema-link' items (ACTIVE = 'N').
-- Without them the signed-in user is the MOBILE_CONTROL login and the phone is checked by MOBILE_CONTROL + M_MACHINE only.
UPDATE MOBILE_MASTER_CONFIG SET ACTIVE = 'N' WHERE ITEM_KEY IN ('user-login', 'device-check', 'user-schema-link') AND ACTIVE <> 'N';
COMMIT;

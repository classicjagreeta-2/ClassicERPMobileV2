-- Customer-end user check in API 2 (run in the CUSTOMER's database, where its MOBILE_MASTER_CONFIG lives; for the central test
-- database that is CLASSICNEW). It is the reverse of 10_deactivate_user_jag_checks.sql.
--
-- When API 2 issues or refreshes its token (POST /mobile/v1/auth/token and /auth/refresh) it checks, for companies with these items ACTIVE:
--   1. 'user-login'       the ERP user in header x-app-user is in the user table (USER_JAG.USER_ORA, role filter USER_ROLE IN CL,SU)
--   2. 'user-schema-link' that user has a row in USER_SCHEMA_LINK for this company (module filter, and LOCA / UNIT when UNIT_FILTER = 'Y')
-- Refused: 400 user-required, 403 user-not-allowed, 403 no-schema-access. A company with the items off is not checked (as before).
-- The checked user is sealed into API 2's token, and checked again at every refresh, so a user removed from USER_JAG or USER_SCHEMA_LINK
-- loses access at the next refresh (DataApi__TokenHours, default 24).
--
-- user-schema-link OPTIONS (Name=Value;Name=Value):
--   UserColumn=USER_ORA                     the user column of the link table (default USER_ORA)
--   AllowColumn=API_ALLOW;AllowValues=1     the column that says "may use the mobile app" and the values that mean yes. Ask the office what
--                                           API_ALLOW means before setting this: in CLASSICDEV it holds 0, 1 and 35.
-- UNIT_FILTER = 'Y' on the link item: the row must be for the company's LOCA (MVC: LOCA and UNIT). Leave 'N' when users are not tied to one LOCA.
ALTER SESSION SET CURRENT_SCHEMA = CLASSICNEW;

-- 1. switch the two checks on (all companies of this database; use a CTRL_ID row instead to switch on one company only)
UPDATE MOBILE_MASTER_CONFIG SET ACTIVE = 'Y' WHERE ITEM_KEY IN ('user-login', 'user-schema-link') AND ACTIVE <> 'Y';

-- 2. example: only users whose link row says API_ALLOW = 1, for the company's LOCA / UNIT
-- UPDATE MOBILE_MASTER_CONFIG SET UNIT_FILTER = 'Y', OPTIONS = 'AllowColumn=API_ALLOW;AllowValues=1' WHERE ITEM_KEY = 'user-schema-link';

COMMIT;

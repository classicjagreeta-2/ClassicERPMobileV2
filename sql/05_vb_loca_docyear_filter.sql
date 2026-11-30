-- VB companies: filter the customer masters by the company's LOCA and DOC_YEAR (MOBILE_CONTROL.LOCA / DOC_YEAR).
-- Needs API 2 built on or after 27 Nov 2026. RUN IT ONLY AFTER that API 2 is deployed: an older API 2 would add "UNIT = NULL" in VB and return nothing.
--   UNIT_FILTER     = 'Y' in VB means: LOCA = company LOCA   (UNIT is never used in VB)
--   DOC_YEAR_FILTER = 'Y' in VB means: DOC_YEAR = company DOC_YEAR (or the year at the end of the schema name)
-- API 2 applies each condition only where the table really has that column, so a VB table without DOC_YEAR is read by LOCA only.
-- Only the PER-ESTATE masters are filtered (each estate has its own rows): tea-estate, division, dek, section, employee, moisture,
-- plus face and attendance (they get / write the company's LOCA).
-- NOT filtered: the company-wide masters kept once under the head estate (hazira-type, kamjari, leaf-type, sardar - in
-- PAY_BATE_NOR2027 all their rows are LOCA ATE; filtering them would leave BTE / PTE with no Hazira types or jobs), and the
-- CLASSICNEW user tables (user-login, user-schema-link, device-check): supervisors are not tied to one LOCA.
-- Every VB company must then have MOBILE_CONTROL.LOCA set to a LOCA that exists in its data, or its masters come back empty.
-- Undo: run the same UPDATE with 'N'.
ALTER SESSION SET CURRENT_SCHEMA = CLASSICNEW;

UPDATE MOBILE_MASTER_CONFIG
   SET UNIT_FILTER = 'Y', DOC_YEAR_FILTER = 'Y'
 WHERE APP_MODE = 'VB'
   AND ITEM_KEY IN ('tea-estate', 'division', 'dek', 'section', 'employee', 'moisture', 'face-consent', 'face-recognition', 'import-eye');
COMMIT;

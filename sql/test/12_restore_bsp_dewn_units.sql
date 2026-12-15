-- RUN on 12-Dec-2026 (all counts as below, committed; the user confirmed the blank units were a mistake). Puts UNIT = 'DEWN' back on the BSP masters of PAY_BOUGHTLEAF2027 (CLASSICDEV, test data only).
-- Before running it again: ask whoever altered these tables on 12-Dec-2026 (17:37 and 18:22), as the same afternoon M_CATEGORY_UNIT and
-- M_ALLOW_UNIT were created, so the blank units may be part of a planned change.
-- Why: the phone F2FF51F2157F814D (MOBILE_CONTROL CTRL_ID 81) is BSP / DEWN, and API 2 sends only rows with UNIT = 'DEWN'.
-- The earlier unit of each row could not be read back (undo is gone after the ALTER, the history tables have no unit either),
-- so this sets DEWN on EVERY blank BSP row, also on a row that was blank before 12-Dec.
-- The update triggers BFRUPDDEL_* are INVALID since the ALTER; Oracle recompiles them at the first update. They may write history rows.
-- M_HAZIRATYPE and M_MOISTURE still have DEWN. M_MACHINE is left out: the phone's machine 000076 still has DEWN.
WHENEVER SQLERROR EXIT FAILURE ROLLBACK

-- expected row counts (12-Dec-2026 19:21)
UPDATE PAY_BOUGHTLEAF2027.M_SHIFT      SET UNIT = 'DEWN' WHERE LOCA = 'BSP' AND UNIT IS NULL;   --       1
UPDATE PAY_BOUGHTLEAF2027.M_SARDAR     SET UNIT = 'DEWN' WHERE LOCA = 'BSP' AND UNIT IS NULL;   --       2
UPDATE PAY_BOUGHTLEAF2027.M_TEA_ESTATE SET UNIT = 'DEWN' WHERE LOCA = 'BSP' AND UNIT IS NULL;   --      10
UPDATE PAY_BOUGHTLEAF2027.M_DEK        SET UNIT = 'DEWN' WHERE LOCA = 'BSP' AND UNIT IS NULL;   --      13
UPDATE PAY_BOUGHTLEAF2027.M_ELPTYP     SET UNIT = 'DEWN' WHERE LOCA = 'BSP' AND UNIT IS NULL;   --      25
UPDATE PAY_BOUGHTLEAF2027.M_DVSN       SET UNIT = 'DEWN' WHERE LOCA = 'BSP' AND UNIT IS NULL;   --      42
UPDATE PAY_BOUGHTLEAF2027.M_SECT       SET UNIT = 'DEWN' WHERE LOCA = 'BSP' AND UNIT IS NULL;   --     447
UPDATE PAY_BOUGHTLEAF2027.M_KAMJARI    SET UNIT = 'DEWN' WHERE LOCA = 'BSP' AND UNIT IS NULL;   --  10 846
UPDATE PAY_BOUGHTLEAF2027.M_EMPL       SET UNIT = 'DEWN' WHERE LOCA = 'BSP' AND UNIT IS NULL;   -- 127 551

-- compare the counts, then type COMMIT; (or ROLLBACK;) yourself

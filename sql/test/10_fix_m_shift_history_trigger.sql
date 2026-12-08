-- CLASSICDEV, PAY_BOUGHTLEAF2027: repair the history trigger of M_SHIFT (BFRUPDDEL_M_SHIFT).
-- The trigger (12-Aug-2026) copies the old row into M_SHIFTT before an UPDATE / DELETE. M_SHIFT was changed on 30-Sep-2026 to new
-- column names, M_SHIFTT and the trigger were not, so the trigger has been INVALID since then and every UPDATE / DELETE on M_SHIFT
-- fails with ORA-04098 (ERP screens included).
-- This version reads the NEW M_SHIFT names and writes the unchanged M_SHIFTT columns (same types and sizes). Logic is as before:
-- delete -> history row; update -> history row unless the new DTAG is 'D'.
-- Not kept in history (M_SHIFTT has no column for them): SAT_END_AT, GENERAL_SHIFT.
-- The same broken trigger in PAY_BOUGHTLF2027 is fixed by 11_fix_m_shift_history_trigger_boughtlf.sql.
-- Run as one statement (it is PL/SQL).
CREATE OR REPLACE TRIGGER PAY_BOUGHTLEAF2027.BFRUPDDEL_M_SHIFT
BEFORE DELETE OR UPDATE ON PAY_BOUGHTLEAF2027.M_SHIFT
FOR EACH ROW
DECLARE
  v_dtag PAY_BOUGHTLEAF2027.M_SHIFTT.DTAG%TYPE;
BEGIN
  IF DELETING THEN v_dtag := :OLD.DTAG; ELSE v_dtag := :NEW.DTAG; END IF;
  IF DELETING OR (UPDATING AND :NEW.DTAG <> 'D') THEN
    INSERT INTO PAY_BOUGHTLEAF2027.M_SHIFTT (
      ID, LOCA, UNIT, GLOCA, CODE, DESCN, TOT_HRS, LUN_HRS, SHIFT_FROM, SHIFT_TO, SHIFT_GRAC, LUNCH_FROM, LUNCH_TO, LUNCH_GRAC,
      SHIFT_TYPE, PTYPE, SCHEMA_TYPE, U_NAME, U_ENTDT, U_NAMENEW, U_ENTDTNEW, O_USER, T_ID, DTAG, O_USERNEW, T_IDNEW,
      LOCKEDBYUSERID, LOCKEDUNTIL)
    VALUES (
      :OLD.ID, :OLD.LOCA, :OLD.UNIT, :OLD.GLOCA, :OLD.PK_SHIFT_CODE, :OLD.DESCRIPTION, :OLD.TOTAL_HOURS, :OLD.TOTAL_LUNCH_HOURS,
      :OLD.SHIFT_START_FROM, :OLD.SHIFT_END_AT, :OLD.SHIFT_GRACE_PERIOD, :OLD.LUNCH_START_FROM, :OLD.LUNCH_END_AT, :OLD.LUNCH_GRACE_PERIOD,
      :OLD.SHIFT_TYPE, :OLD.PTYPE, :OLD.SCHEMA_TYPE, :OLD.USER_NAME, :OLD.USER_ENTDT, :OLD.USER_NAME_NEW, :OLD.USER_ENTDT_NEW,
      :OLD.OS_USER, :OLD.TERMINAL_ID,
      v_dtag,
      :OLD.O_USERNEW, :OLD.T_IDNEW, :OLD.LOCKEDBYUSERID, :OLD.LOCKEDUNTIL);
  END IF;
END;

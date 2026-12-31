import { ChargeBasis } from "@/api/generated/model"
import { tr } from "./i18n.ts"

/** The ways to charge, in the order they are offered. The amounts are worked out by the server (BL.Work.Charge). */
export const chargeBases: { basis: ChargeBasis; label: string; explains: string }[] = [
  { basis: ChargeBasis.Standard, label: tr("Standard"), explains: tr("Always the standard fee, whatever the time.") },
  { basis: ChargeBasis.Hourly, label: tr("Hourly"), explains: tr("Actual time × hourly rate.") },
  { basis: ChargeBasis.AtLeastStandard, label: tr("At least standard"), explains: tr("The standard fee, or actual time × hourly rate when that is more.") },
  {
    basis: ChargeBasis.StandardPlusExtra,
    label: tr("Standard + extra time"),
    explains: tr("The standard fee, plus the hourly rate for every minute above the standard time."),
  },
  { basis: ChargeBasis.Included, label: tr("Included"), explains: tr("The time is recorded and charged at €0, because a fixed price covers it.") },
]

/** The ways to charge that use the standard fee, so where "once per dossier" matters. */
export const usesFee = (basis: ChargeBasis): boolean => basis !== ChargeBasis.Hourly && basis !== ChargeBasis.Included

export const chargeBasisLabel = (basis: ChargeBasis): string => chargeBases.find((b) => b.basis === basis)?.label ?? basis

export const chargeBasisExplains = (basis: ChargeBasis): string => chargeBases.find((b) => b.basis === basis)?.explains ?? ""

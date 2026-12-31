import type React from "react"
import { PageHeader } from "@/components/ui/field"
import { tr } from "@/lib/i18n"

/** A page opened by address without the permission for it: says so, instead of a page full of errors. */
const NoAccess: React.FC = () => (
  <PageHeader title={tr("No access")} description={tr("Your role does not include this page. Ask your firm's admin if you need it.")} />
)

export default NoAccess

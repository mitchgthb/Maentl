import type React from "react"
import { Navigate, NavLink, Outlet, useLocation } from "react-router"
import {
  CalendarDays,
  Cloud,
  Download,
  FlaskConical,
  KeyRound,
  Laptop,
  LayoutDashboard,
  Network,
  ScrollText,
  ShieldCheck,
  SlidersHorizontal,
  Tag,
  Target,
  User,
  Users,
  type LucideIcon,
} from "lucide-react"
import NoAccess from "@/components/NoAccess"
import { useAuth } from "@/context/AuthContext"
import { tabsFor, type Section } from "@/lib/pages"
import { can } from "@/lib/roles"
import { InSection } from "@/lib/section"

const icons: Record<string, LucideIcon> = {
  "/account/profile": User,
  "/account/security": KeyRound,
  "/account/devices": Laptop,
  "/account/data": ShieldCheck,
  "/account/accuracy": Target,
  "/reports/firm-overview": LayoutDashboard,
  "/reports/team-week": CalendarDays,
  "/reports/pilot": FlaskConical,
  "/reports/export": Download,
  "/settings/general": SlidersHorizontal,
  "/settings/people": Users,
  "/settings/teams": Network,
  "/settings/devices": Laptop,
  "/settings/services": Tag,
  "/settings/microsoft365": Cloud,
  "/settings/audit": ScrollText,
}

/** A section's title and tabs, with the opened page under them. The section's own address opens its first tab. */
const SectionLayout: React.FC<{ section: Section }> = ({ section }) => {
  const { user } = useAuth()
  const { pathname } = useLocation()
  const tabs = tabsFor(section, (permission) => can(user, permission))

  if (tabs.length === 0) return <NoAccess />
  if (pathname.replace(/\/+$/, "") === section.path) return <Navigate to={tabs[0].path} replace />

  return (
    <InSection value={true}>
      <h1 className="mb-3 text-2xl font-semibold tracking-tight">{section.title}</h1>
      {tabs.length > 1 && (
        <nav aria-label={section.title} className="mb-6 flex flex-wrap gap-x-6 border-b">
          {tabs.map(({ path, label }) => {
            const Icon = icons[path]
            return (
              <NavLink
                key={path}
                to={path}
                className={({ isActive }) =>
                  `-mb-px flex items-center gap-2 border-b-2 py-2 text-sm font-medium transition-colors ${
                    isActive ? "border-blue-500 text-blue-700" : "border-transparent text-muted-foreground hover:text-foreground"
                  }`
                }
              >
                {Icon && <Icon aria-hidden className="h-4 w-4 shrink-0" />}
                {label}
              </NavLink>
            )
          })}
        </nav>
      )}
      {tabs.some((tab) => tab.path === pathname.replace(/\/+$/, "")) ? <Outlet /> : <NoAccess />}
    </InSection>
  )
}

export default SectionLayout

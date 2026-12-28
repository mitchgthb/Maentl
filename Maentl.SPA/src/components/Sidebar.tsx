import type React from "react"
import { NavLink } from "react-router"
import {
  BookOpen, Briefcase, CalendarDays, ChartColumn, ChartNoAxesCombined, CheckCheck, Clock, Download, Fingerprint, Inbox, Laptop, MonitorSmartphone, ScrollText, Settings, ShieldCheck,
  Target, UserCog, Users, UsersRound,
} from "lucide-react"
import { useGetTimeTodo } from "@/api/generated/endpoints/time-entries/time-entries"
import { useAuth } from "@/context/AuthContext"
import { can, type Permission } from "@/lib/roles"

interface NavItem {
  path: string
  label: string
  icon: typeof Inbox
  needs?: Permission
}

const workItems: NavItem[] = [
  { path: "/inbox", label: "Inbox", icon: Inbox, needs: "OwnWork" },
  { path: "/time", label: "My time", icon: Clock, needs: "OwnWork" },
  { path: "/my-accuracy", label: "My accuracy", icon: Target, needs: "OwnWork" },
  { path: "/dossiers", label: "Dossiers", icon: Briefcase },
  { path: "/clients", label: "Clients", icon: Users },
  { path: "/services", label: "Services", icon: BookOpen },
  { path: "/devices", label: "My devices", icon: Laptop, needs: "OwnWork" },
  { path: "/my-data", label: "My data", icon: Fingerprint },
  { path: "/security", label: "Security", icon: ShieldCheck },
]

const teamItems: NavItem[] = [
  { path: "/firm-overview", label: "Firm overview", icon: ChartColumn, needs: "FirmTime" },
  { path: "/team-week", label: "Team week", icon: CalendarDays, needs: "TimeView" },
  { path: "/approvals", label: "Approvals", icon: CheckCheck, needs: "TimeApprove" },
  { path: "/pilot-report", label: "Pilot report", icon: ChartNoAxesCombined, needs: "FirmTime" },
  { path: "/export", label: "Export", icon: Download, needs: "TimeExport" },
]

const adminItems: NavItem[] = [
  { path: "/people", label: "People", icon: UserCog, needs: "UsersManage" },
  { path: "/teams", label: "Teams", icon: UsersRound, needs: "UsersManage" },
  { path: "/firm-devices", label: "Firm devices", icon: MonitorSmartphone, needs: "DevicesManage" },
  { path: "/firm-settings", label: "Firm settings", icon: Settings, needs: "SettingsManage" },
  { path: "/audit", label: "Audit log", icon: ScrollText, needs: "AuditView" },
]

/** How many things wait on a page, by its path. */
type Counts = Record<string, { count: number; what: string }>

const Links: React.FC<{ items: NavItem[]; counts?: Counts }> = ({ items, counts = {} }) =>
  items.map(({ path, label, icon: Icon }) => (
    <NavLink
      key={path}
      to={path}
      className={({ isActive }) =>
        `flex items-center gap-2 rounded px-4 py-2 transition-colors ${
          isActive ? "bg-blue-500 text-white" : "text-gray-700 hover:bg-gray-100"
        }`
      }
    >
      <Icon className="h-4 w-4 shrink-0" />
      {label}
      {counts[path]?.count > 0 && (
        <span className="ml-auto rounded-full bg-amber-100 px-2 py-0.5 text-xs font-medium text-amber-800">
          {counts[path].count} <span className="sr-only">{counts[path].what}</span>
        </span>
      )}
    </NavLink>
  ))

const Heading: React.FC<{ children: string }> = ({ children }) => (
  <h2 className="mt-4 px-4 py-1 text-xs font-semibold uppercase tracking-wide text-gray-500">{children}</h2>
)

const Sidebar: React.FC = () => {
  const { user } = useAuth()
  const mine = (items: NavItem[]) => items.filter((item) => !item.needs || can(user, item.needs))
  const team = mine(teamItems)
  const admin = mine(adminItems)
  const todo = useGetTimeTodo({ query: { enabled: can(user, "OwnWork"), refetchInterval: 5 * 60_000 } }).data?.data

  return (
    <aside className="flex min-h-screen w-64 flex-col border-r border-gray-200 bg-white p-4 shadow-sm">
      <div className="mb-8 text-2xl font-bold">Midiora</div>
      <nav className="flex flex-col gap-1">
        <Links items={mine(workItems)} counts={{ "/time": { count: todo?.returned ?? 0, what: "returned" } }} />
        {team.length > 0 && (
          <>
            <Heading>{can(user, "FirmTime") ? "Firm" : "Team"}</Heading>
            <Links items={team} counts={{ "/approvals": { count: todo?.waiting ?? 0, what: "waiting for approval" } }} />
          </>
        )}
        {admin.length > 0 && (
          <>
            <Heading>Firm admin</Heading>
            <Links items={admin} />
          </>
        )}
      </nav>
    </aside>
  )
}

export default Sidebar

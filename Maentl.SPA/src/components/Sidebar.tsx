import type React from "react"
import { NavLink } from "react-router"
import { Briefcase, ChartColumn, CheckCheck, Clock, Inbox, ListChecks, Settings, Users } from "lucide-react"
import { useGetTimeTodo } from "@/api/generated/endpoints/time-entries/time-entries"
import { useAuth } from "@/context/AuthContext"
import { firmSettings, reports, tabsFor } from "@/lib/pages"
import { can } from "@/lib/roles"
import { stepsLeft } from "@/lib/setup"
import { useFirmSteps } from "@/lib/useSetup"

interface NavItem {
  path: string
  label: string
  icon: typeof Inbox
}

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

/** Daily work only. Settings and reports are sections with tabs (lib/pages.ts); one's own account is behind the name at the top. */
const Sidebar: React.FC = () => {
  const { user } = useAuth()
  const works = can(user, "OwnWork")
  const has = (section: typeof reports) => tabsFor(section, (permission) => can(user, permission)).length > 0
  const todo = useGetTimeTodo({ query: { enabled: works, refetchInterval: 5 * 60_000 } }).data?.data

  const { steps } = useFirmSteps()
  const left = steps ? stepsLeft(steps) : 0

  const daily: NavItem[] = [
    // Only until the firm can work; the page itself stays reachable at its address.
    ...(left > 0 ? [{ path: "/setup", label: "Set up your firm", icon: ListChecks }] : []),
    ...(works
      ? [
          { path: "/inbox", label: "Inbox", icon: Inbox },
          { path: "/time", label: "My time", icon: Clock },
          { path: "/clients", label: "Clients", icon: Users },
          { path: "/dossiers", label: "Dossiers", icon: Briefcase },
        ]
      : []),
    ...(can(user, "TimeApprove") ? [{ path: "/approvals", label: "Approvals", icon: CheckCheck }] : []),
    ...(has(reports) ? [{ path: reports.path, label: reports.title, icon: ChartColumn }] : []),
  ]

  return (
    <aside className="sticky top-0 flex h-screen w-64 shrink-0 flex-col overflow-y-auto border-r border-gray-200 bg-white p-4 shadow-sm">
      <div className="mb-8 text-2xl font-bold">Midiora</div>
      <nav aria-label="Main" className="flex flex-1 flex-col gap-1">
        <Links
          items={daily}
          counts={{
            "/setup": { count: left, what: left === 1 ? "step to do" : "steps to do" },
            "/time": { count: todo?.returned ?? 0, what: "returned" },
            "/approvals": { count: todo?.waiting ?? 0, what: "waiting for approval" },
          }}
        />
        {has(firmSettings) && (
          <div className="mt-auto border-t pt-3">
            <Links items={[{ path: firmSettings.path, label: firmSettings.title, icon: Settings }]} />
          </div>
        )}
      </nav>
    </aside>
  )
}

export default Sidebar

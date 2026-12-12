import type React from "react"
import { NavLink } from "react-router"
import {
  BookOpen, Briefcase, CheckCheck, Clock, Inbox, Laptop, MonitorSmartphone, ScrollText, Settings, ShieldCheck, UserCog, Users, UsersRound,
} from "lucide-react"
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
  { path: "/approvals", label: "Approvals", icon: CheckCheck, needs: "TimeApprove" },
  { path: "/dossiers", label: "Dossiers", icon: Briefcase },
  { path: "/clients", label: "Clients", icon: Users },
  { path: "/services", label: "Services", icon: BookOpen },
  { path: "/devices", label: "My devices", icon: Laptop, needs: "OwnWork" },
  { path: "/security", label: "Security", icon: ShieldCheck },
]

const adminItems: NavItem[] = [
  { path: "/people", label: "People", icon: UserCog, needs: "UsersManage" },
  { path: "/teams", label: "Teams", icon: UsersRound, needs: "UsersManage" },
  { path: "/firm-devices", label: "Firm devices", icon: MonitorSmartphone, needs: "DevicesManage" },
  { path: "/firm-settings", label: "Firm settings", icon: Settings, needs: "SettingsManage" },
  { path: "/audit", label: "Audit log", icon: ScrollText, needs: "AuditView" },
]

const Links: React.FC<{ items: NavItem[] }> = ({ items }) =>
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
    </NavLink>
  ))

const Sidebar: React.FC = () => {
  const { user } = useAuth()
  const mine = (items: NavItem[]) => items.filter((item) => !item.needs || can(user, item.needs))
  const admin = mine(adminItems)

  return (
    <aside className="flex min-h-screen w-64 flex-col border-r border-gray-200 bg-white p-4 shadow-sm">
      <div className="mb-8 text-2xl font-bold">TaxFlow</div>
      <nav className="flex flex-col gap-1">
        <Links items={mine(workItems)} />
        {admin.length > 0 && (
          <>
            <h2 className="mt-4 px-4 py-1 text-xs font-semibold uppercase tracking-wide text-gray-500">Firm admin</h2>
            <Links items={admin} />
          </>
        )}
      </nav>
    </aside>
  )
}

export default Sidebar

import type React from "react"
import { NavLink } from "react-router"
import { BookOpen, Briefcase, CheckCheck, Clock, Inbox, Laptop, Users } from "lucide-react"
import { useAuth } from "@/context/AuthContext"
import { isManager } from "@/lib/roles"

const navItems = [
  { path: "/inbox", label: "Inbox", icon: Inbox },
  { path: "/time", label: "My time", icon: Clock },
  { path: "/dossiers", label: "Dossiers", icon: Briefcase },
  { path: "/clients", label: "Clients", icon: Users },
  { path: "/services", label: "Services", icon: BookOpen },
  { path: "/approvals", label: "Approvals", icon: CheckCheck, managerOnly: true },
  { path: "/devices", label: "Devices", icon: Laptop },
]

const Sidebar: React.FC = () => {
  const { user } = useAuth()
  const manager = isManager(user)

  return (
    <aside className="flex h-screen w-64 flex-col border-r border-gray-200 bg-white p-4 shadow-sm">
      <div className="mb-8 text-2xl font-bold">TaxFlow</div>
      <nav className="flex flex-col gap-1">
        {navItems
          .filter((item) => !item.managerOnly || manager)
          .map(({ path, label, icon: Icon }) => (
            <NavLink
              key={path}
              to={path}
              className={({ isActive }) =>
                `flex items-center gap-2 rounded px-4 py-2 transition-colors ${
                  isActive ? "bg-blue-500 text-white" : "text-gray-700 hover:bg-gray-100"
                }`
              }
            >
              <Icon className="h-4 w-4" />
              {label}
            </NavLink>
          ))}
      </nav>
    </aside>
  )
}

export default Sidebar

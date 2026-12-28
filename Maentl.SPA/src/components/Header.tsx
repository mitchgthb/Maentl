import type React from "react"
import { Link, NavLink, useNavigate } from "react-router"
import { CircleUser, LogOut, Pause } from "lucide-react"
import { Button } from "@/components/ui/button"
import { useAuth } from "@/context/AuthContext"
import { useMyData } from "@/lib/myData"
import { can } from "@/lib/roles"
import { logout } from "@/services/authService"

const Header: React.FC = () => {
  const { user, refresh } = useAuth()
  const navigate = useNavigate()
  const pause = useMyData(can(user, "OwnWork")).data?.data.pause

  const signOut = async () => {
    try {
      await logout()
    } catch {
      // The session had already ended: signed out either way. refresh() asks the server.
    } finally {
      await refresh()
      navigate("/login", { replace: true })
    }
  }

  return (
    <header className="w-full h-16 bg-white border-b border-gray-200 flex items-center justify-between px-6 shadow-sm z-10">
      <div className="text-xl font-semibold tracking-tight">Midiora</div>
      {user && (
        <div className="flex items-center gap-4 text-sm">
          {pause?.paused && (
            <Link to="/account/data" className="flex items-center gap-1 rounded-full bg-amber-100 px-3 py-1 font-medium text-amber-800">
              <Pause className="h-4 w-4" /> Recording paused
            </Link>
          )}
          <NavLink
            to="/account"
            title="My account"
            className={({ isActive }) => `flex items-center gap-2 rounded px-3 py-2 transition-colors hover:bg-gray-100 ${isActive ? "font-medium text-blue-700" : "text-gray-700"}`}
          >
            <CircleUser className="h-4 w-4" />
            {user.name}
            <span className="sr-only">, my account</span>
          </NavLink>
          <Button variant="outline" size="sm" onClick={signOut}>
            <LogOut className="mr-2 h-4 w-4" />
            Sign out
          </Button>
        </div>
      )}
    </header>
  )
}

export default Header

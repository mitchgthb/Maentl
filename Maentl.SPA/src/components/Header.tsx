import type React from "react"
import { useNavigate } from "react-router"
import { LogOut } from "lucide-react"
import { Button } from "@/components/ui/button"
import { useAuth } from "@/context/AuthContext"
import { logout } from "@/services/authService"

const Header: React.FC = () => {
  const { user, refresh } = useAuth()
  const navigate = useNavigate()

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
      <div className="text-xl font-semibold tracking-tight">TaxFlow</div>
      {user && (
        <div className="flex items-center gap-4 text-sm">
          <span className="text-muted-foreground">{user.name}</span>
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

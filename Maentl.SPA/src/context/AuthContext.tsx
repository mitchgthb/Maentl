import { createContext, useContext, useEffect, useState, type ReactNode } from "react"
import { getSessionUser, type SessionUser } from "../services/authService"

// UI convenience only: the server enforces every permission on every request.
interface AuthContextType {
  isAuthenticated: boolean
  user: SessionUser | null
  loading: boolean
}

const AuthContext = createContext<AuthContextType | undefined>(undefined)

// eslint-disable-next-line react-refresh/only-export-components
export const useAuth = (): AuthContextType => {
  const context = useContext(AuthContext)
  if (!context) {
    throw new Error("useAuth must be used within an AuthProvider")
  }
  return context
}

export const AuthProvider = ({ children }: { children: ReactNode }) => {
  const [user, setUser] = useState<SessionUser | null>(null)
  const [loading, setLoading] = useState<boolean>(true)

  useEffect(() => {
    getSessionUser()
      .then(setUser)
      .finally(() => setLoading(false))
  }, [])

  return (
    <AuthContext.Provider value={{ isAuthenticated: user !== null, user, loading }}>
      {children}
    </AuthContext.Provider>
  )
}

import { createContext, useContext, type ReactNode } from "react"
import { useQuery } from "@tanstack/react-query"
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
  const session = useQuery({ queryKey: ["session"], queryFn: getSessionUser, retry: false })
  const user = session.data ?? null

  return (
    <AuthContext.Provider value={{ isAuthenticated: user !== null, user, loading: session.isPending }}>
      {children}
    </AuthContext.Provider>
  )
}

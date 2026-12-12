import { createContext, useContext, useEffect, type ReactNode } from "react"
import { useQuery, useQueryClient } from "@tanstack/react-query"
import { getSessionUser, type SessionUser } from "../services/authService"

// UI convenience only: the server enforces every permission on every request.
interface AuthContextType {
  isAuthenticated: boolean
  /** Signed in and the second factor is done: full access. */
  isFullySignedIn: boolean
  user: SessionUser | null
  loading: boolean
  /** Re-reads the session after login, MFA setup or logout. */
  refresh: () => Promise<void>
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
  const queryClient = useQueryClient()
  const session = useQuery({ queryKey: ["session"], queryFn: getSessionUser, retry: false })
  const user = session.data ?? null

  // The server ended this session (signed out elsewhere, role changed, deactivated, expired): forget
  // everything it loaded and go to the sign-in page, instead of showing errors on stale data.
  useEffect(() => {
    const ended = () => {
      queryClient.setQueryData(["session"], null)
      queryClient.removeQueries({ predicate: (q) => q.queryKey[0] !== "session" })
    }
    window.addEventListener("taxflow:unauthorized", ended)
    return () => window.removeEventListener("taxflow:unauthorized", ended)
  }, [queryClient])

  const refresh = async () => {
    // Drop all cached data from the previous session, then load the new one.
    queryClient.removeQueries({ predicate: (q) => q.queryKey[0] !== "session" })
    await queryClient.invalidateQueries({ queryKey: ["session"] })
  }

  return (
    <AuthContext.Provider
      value={{
        isAuthenticated: user !== null,
        isFullySignedIn: user?.mfa === true,
        user,
        loading: session.isPending,
        refresh,
      }}
    >
      {children}
    </AuthContext.Provider>
  )
}

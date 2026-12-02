// Session handling through the Backend-for-Frontend (BFF).
// The browser never sees or stores a token: the BFF keeps tokens server-side and
// gives the browser only an HttpOnly, Secure, SameSite=Strict session cookie.
// The /bff/* endpoints are built in Phase 1 week 2 (identity + tenancy).

export interface SessionUser {
  id: string
  name: string
  email: string
  roles: string[]
}

const BFF_BASE = import.meta.env.VITE_BFF_BASE_URL ?? ""

/** Starts the login flow; the BFF redirects to the identity server and back. */
export const login = (returnUrl: string = window.location.pathname): void => {
  window.location.assign(`${BFF_BASE}/bff/login?returnUrl=${encodeURIComponent(returnUrl)}`)
}

/** Ends the session on the server; the BFF clears the cookie. */
export const logout = (): void => {
  window.location.assign(`${BFF_BASE}/bff/logout`)
}

/** Returns the signed-in user, or null when there is no valid session. */
export const getSessionUser = async (): Promise<SessionUser | null> => {
  try {
    const res = await fetch(`${BFF_BASE}/bff/user`, {
      credentials: "include",
      headers: { "X-CSRF": "1" },
    })
    if (!res.ok) return null
    return (await res.json()) as SessionUser
  } catch {
    return null
  }
}

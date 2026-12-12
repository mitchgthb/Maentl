// Session handling through the Backend-for-Frontend (BFF) endpoints of the API.
// The browser never sees or stores a token: it only has an HttpOnly, Secure,
// SameSite=Strict session cookie that JavaScript cannot read.
// All calls are same-origin (the Vite dev server proxies /bff to the API).

import { askPasskey, createPasskey } from "@/lib/passkeys"
import { fetchWithStepUp } from "@/lib/stepUp"

export interface SessionUser {
  id: string
  name: string
  email: string
  roles: string[]
  /** What this person may do, as the server has it now. Decides what is shown; the API checks every request. */
  permissions: string[]
  tenantId: string | null
  /** This session was completed with a second factor. */
  mfa: boolean
  /** The account has an authenticator app set up. */
  mfaEnrolled: boolean
  hasPasskey: boolean
}

export type LoginStatus = "signed_in" | "mfa_required" | "mfa_enrollment_required"

export interface MfaSetup {
  sharedKey: string
  authenticatorUri: string
}

export class AuthError extends Error {}

async function bff<T>(path: string, init: RequestInit = {}): Promise<T> {
  const res = await fetchWithStepUp(() =>
    fetch(`/bff${path}`, {
      ...init,
      credentials: "same-origin",
      headers: { "Content-Type": "application/json", "X-CSRF": "1", ...init.headers },
    }),
  )
  if (!res.ok) {
    // On these the session is over; on the sign-in calls a 401 is a wrong password.
    if (res.status === 401 && /^\/(passkeys|step-up)/.test(path)) window.dispatchEvent(new Event("taxflow:unauthorized"))
    let message = `Request failed (${res.status}).`
    try {
      const problem = (await res.json()) as { title?: string }
      if (problem.title) message = problem.title
    } catch {
      /* not JSON */
    }
    throw new AuthError(message)
  }
  return res.status === 204 ? (undefined as T) : ((await res.json()) as T)
}

const post = <T>(path: string, body?: unknown) =>
  bff<T>(path, { method: "POST", body: body === undefined ? undefined : JSON.stringify(body) })

export const login = async (email: string, password: string): Promise<LoginStatus> =>
  (await post<{ status: LoginStatus }>("/login", { email, password })).status

/** The first password of an invited person. Signs them in; setting up MFA is next. */
export const acceptInvitation = (userId: string, token: string, password: string): Promise<void> =>
  post<void>("/invitation", { userId, token, password })

export const loginWithMfaCode = async (code: string): Promise<LoginStatus> =>
  (await post<{ status: LoginStatus }>("/login/mfa", { code })).status

export const loginWithRecoveryCode = async (code: string): Promise<LoginStatus> =>
  (await post<{ status: LoginStatus }>("/login/recovery", { code })).status

export const loginWithPasskey = async (): Promise<LoginStatus> => {
  const credential = await askPasskey(await post<PublicKeyCredentialRequestOptionsJSON>("/login/passkey/options"))
  return (await post<{ status: LoginStatus }>("/login/passkey", { credential })).status
}

export const stepUpWithCode = (code: string): Promise<void> => post<void>("/step-up", { code })

export const stepUpWithPasskey = async (): Promise<void> => {
  const credential = await askPasskey(await post<PublicKeyCredentialRequestOptionsJSON>("/step-up/passkey/options"))
  await post<void>("/step-up/passkey", { credential })
}

export interface Passkey {
  id: string
  name: string
  createdAt: string
}

export const listPasskeys = (): Promise<Passkey[]> => bff<Passkey[]>("/passkeys")

export const addPasskey = async (name: string): Promise<Passkey> => {
  const credential = await createPasskey(await post<PublicKeyCredentialCreationOptionsJSON>("/passkeys/options"))
  return post<Passkey>("/passkeys", { name, credential })
}

export const removePasskey = (id: string): Promise<void> =>
  bff<void>(`/passkeys/${encodeURIComponent(id)}`, { method: "DELETE" })

export const logout = (): Promise<void> => post<void>("/logout")

export const getMfaSetup = (): Promise<MfaSetup> => bff<MfaSetup>("/mfa/setup")

export const enableMfa = async (code: string): Promise<string[]> =>
  (await post<{ recoveryCodes: string[] }>("/mfa/enable", { code })).recoveryCodes

/** Returns the signed-in user, or null when there is no valid session. */
export const getSessionUser = async (): Promise<SessionUser | null> => {
  try {
    return await bff<SessionUser>("/user")
  } catch {
    return null
  }
}

/**
 * Only same-site paths are allowed as a return target (no "//host" or "https://..."),
 * so the login page cannot be used as an open redirect.
 */
export const safeReturnUrl = (value: string | null): string =>
  value && value.startsWith("/") && !value.startsWith("//") && !value.startsWith("/\\") ? value : "/"

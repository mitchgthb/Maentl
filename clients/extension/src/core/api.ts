// The Midiora API as a device sees it: pair once with a code, exchange the device secret for
// short-lived tokens, send activity. Nothing else is reachable with a device token.

export const CLIENT_ID = "maentl-extension"
const DEVICE_GRANT = "urn:midiora:params:oauth:grant-type:device_credential"

export interface Credential {
  server: string
  tenantId: string
  deviceId: string
  deviceSecret: string
  userEmail: string
}

export interface ActivityRequest {
  source: "Browser"
  startedAt: string
  endedAt: string
  app: string
  title: string | null
  reference: string | null
  contentHash: string
  signals: string[] | null
}

export interface Session {
  deviceId: string
  deviceName: string
  userEmail: string
  userName: string | null
  browserDomains: string[]
  /** Paused in the web app, for all the user's devices. */
  paused?: boolean
  /** When that pause ends; null: when the user resumes there. */
  pausedUntil?: string | null
}

/** A pause as this extension keeps it: the time it ends, -1 until resumed, null for none. */
export const webPause = (session: Pick<Session, "paused" | "pausedUntil">): number | null =>
  session.paused ? (session.pausedUntil ? Date.parse(session.pausedUntil) : -1) : null

export const pauseRuns = (until: number | null | undefined, now = Date.now()): boolean =>
  until === -1 || (typeof until === "number" && until > now)

export type ApiErrorKind = "offline" | "revoked" | "rejected" | "invalid"

export class ApiError extends Error {
  readonly kind: ApiErrorKind
  constructor(kind: ApiErrorKind, message: string) {
    super(message)
    this.kind = kind
  }
}

const LOOPBACK = new Set(["localhost", "127.0.0.1", "[::1]"])

/** The server address as an origin. HTTPS only, except for this computer (local testing). */
export function validateServer(input: string): string {
  let url: URL
  try {
    url = new URL(input.trim())
  } catch {
    throw new ApiError("invalid", "Enter the Midiora address, for example https://midiora.yourfirm.nl.")
  }
  const local = LOOPBACK.has(url.hostname)
  if (url.protocol !== "https:" && !(url.protocol === "http:" && local)) {
    throw new ApiError("invalid", "The address must start with https://.")
  }
  if (url.username || url.password) throw new ApiError("invalid", "The address cannot contain a user name or password.")
  return url.origin
}

type Fetch = typeof fetch

export class MidioraApi {
  private token: { value: string; expires: number; deviceId: string } | null = null
  private readonly fetchImpl: Fetch
  private readonly now: () => number

  constructor(fetchImpl: Fetch = (...args) => fetch(...args), now: () => number = Date.now) {
    this.fetchImpl = fetchImpl
    this.now = now
  }

  /** Redeems a pairing code; the credential comes back once and is kept by the caller. */
  async enrol(server: string, code: string, name: string, platform: string): Promise<Credential> {
    const res = await this.request(`${server}/api/devices/enrol`, {
      method: "POST",
      headers: { "Content-Type": "application/json", "X-CSRF": "1" },
      body: JSON.stringify({ code, name, kind: "BrowserExtension", platform }),
    })
    if (res.status === 400 || res.status === 404) throw new ApiError("invalid", await problem(res, "The pairing code is not valid or has expired."))
    if (!res.ok) throw new ApiError("offline", `Midiora answered ${res.status}. Try again later.`)
    const body = (await res.json()) as { tenantId: string; deviceId: string; deviceSecret: string; userEmail: string }
    return { server, tenantId: body.tenantId, deviceId: body.deviceId, deviceSecret: body.deviceSecret, userEmail: body.userEmail }
  }

  async session(credential: Credential): Promise<Session> {
    const res = await this.authorized(credential, `${credential.server}/api/ingest/session`, { method: "GET" })
    return (await res.json()) as Session
  }

  /** Sends one batch. Throws "rejected" when the server refuses its content (the caller then sends item by item). */
  async send(credential: Credential, activities: ActivityRequest[]): Promise<{ accepted: number; duplicates: number; expired: number }> {
    const res = await this.authorized(credential, `${credential.server}/api/ingest/activities`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ activities }),
    })
    const body = (await res.json()) as { accepted: number; duplicates: number; expired?: number }
    return { accepted: body.accepted, duplicates: body.duplicates, expired: body.expired ?? 0 }
  }

  forgetToken(): void {
    this.token = null
  }

  private async authorized(credential: Credential, url: string, init: RequestInit, retried = false): Promise<Response> {
    const token = await this.accessToken(credential)
    const headers = new Headers(init.headers)
    headers.set("Authorization", `Bearer ${token}`)
    const res = await this.request(url, { ...init, headers })
    if (res.ok) return res

    if (res.status === 401 && !retried) {
      this.token = null
      return this.authorized(credential, url, init, true)
    }
    if (res.status === 403) {
      // Revoked devices are refused here before their token runs out: check with a fresh token.
      this.token = null
      await this.accessToken(credential)
      throw new ApiError("rejected", await problem(res, "Midiora refused this activity."))
    }
    if (res.status === 400) throw new ApiError("rejected", await problem(res, "Midiora refused this activity."))
    throw new ApiError("offline", `Midiora answered ${res.status}.`)
  }

  private async accessToken(credential: Credential): Promise<string> {
    if (this.token && this.token.deviceId === credential.deviceId && this.token.expires - 60_000 > this.now()) return this.token.value
    const res = await this.request(`${credential.server}/connect/token`, {
      method: "POST",
      headers: { "Content-Type": "application/x-www-form-urlencoded" },
      body: new URLSearchParams({
        grant_type: DEVICE_GRANT,
        client_id: CLIENT_ID,
        tenant_id: credential.tenantId,
        device_id: credential.deviceId,
        device_secret: credential.deviceSecret,
      }).toString(),
    })
    if (res.status === 400 || res.status === 401 || res.status === 403) {
      throw new ApiError("revoked", "This browser is no longer paired with Midiora. Pair it again.")
    }
    if (!res.ok) throw new ApiError("offline", `Midiora answered ${res.status}.`)
    const body = (await res.json()) as { access_token: string; expires_in: number }
    this.token = { value: body.access_token, expires: this.now() + body.expires_in * 1000, deviceId: credential.deviceId }
    return body.access_token
  }

  private async request(url: string, init: RequestInit): Promise<Response> {
    try {
      // No cookies, no redirects (a redirect could carry the secret elsewhere), no cache.
      return await this.fetchImpl(url, {
        ...init,
        credentials: "omit",
        redirect: "error",
        cache: "no-store",
        signal: AbortSignal.timeout(20_000),
      })
    } catch {
      throw new ApiError("offline", "Midiora cannot be reached.")
    }
  }
}

async function problem(res: Response, fallback: string): Promise<string> {
  try {
    const body = (await res.json()) as { title?: string; detail?: string }
    return body.detail || body.title || fallback
  } catch {
    return fallback
  }
}

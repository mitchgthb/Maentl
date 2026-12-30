import { oneLine } from "./redact.ts"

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
  // An end that cannot be read is no reason to go on recording.
  session.paused ? (session.pausedUntil ? Date.parse(session.pausedUntil) || -1 : -1) : null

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
  // "https://*" would ask the browser for access to every website.
  if (url.hostname.includes("*")) throw new ApiError("invalid", "Enter the whole address, without *.")
  return url.origin
}

// ---------- answers: whoever gives them, only what is expected gets further than here ----------

const MAX_ANSWER = 1024 * 1024 // the real answers are a few kilobytes
const notMidiora = () => new ApiError("offline", "The answer did not come from Midiora.")

/** The object in the answer, or null when it is anything else: a page of a hotel network, a proxy, nothing. */
async function read(res: Response): Promise<Record<string, unknown> | null> {
  const parts: Uint8Array[] = []
  let size = 0
  try {
    const reader = res.body?.getReader()
    while (reader) {
      const { done, value } = await reader.read()
      if (done) break
      size += value.length
      if (size > MAX_ANSWER) {
        await reader.cancel()
        return null
      }
      parts.push(value)
    }
    const body = JSON.parse(await new Blob(parts as BlobPart[]).text()) as unknown
    return typeof body === "object" && body !== null && !Array.isArray(body) ? (body as Record<string, unknown>) : null
  } catch {
    return null
  }
}

const text = (value: unknown): string | null => (typeof value === "string" && value !== "" ? value : null)
/** Something that can go in a header: no spaces, line breaks or anything outside ASCII. */
const secret = (value: unknown): string | null => (typeof value === "string" && /^[!-~]{1,16384}$/.test(value) ? value : null)
/** Text of the server as it is shown to the user: short, on one line. */
const shown = (value: string) => oneLine(value, 200)

/** The reason Midiora gives, or null when it is no such answer. */
async function reason(res: Response): Promise<string | null> {
  const body = await read(res)
  const found = text(body?.detail) ?? text(body?.title)
  return found && text(body?.title) ? shown(found) : null
}

/** What can be a list of business sites, whoever sent it. */
export const usableDomains = (list: unknown): string[] =>
  Array.isArray(list) ? list.filter((d): d is string => typeof d === "string" && d.length <= 253 && /^[^\s.]+(\.[^\s.]+)+$/.test(d)).slice(0, 500) : []

type Fetch = typeof fetch

export class MidioraApi {
  private token: { value: string; expires: number; deviceId: string } | null = null
  private stop = new AbortController()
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
    if (res.status === 400 || res.status === 404) throw new ApiError("invalid", (await reason(res)) ?? "The pairing code is not valid or has expired.")
    if (!res.ok) throw new ApiError("offline", `Midiora answered ${res.status}. Try again later.`)
    const body = await read(res)
    const [tenantId, deviceId, deviceSecret] = [secret(body?.tenantId), secret(body?.deviceId), secret(body?.deviceSecret)]
    if (!tenantId || !deviceId || !deviceSecret) throw notMidiora()
    return { server, tenantId, deviceId, deviceSecret, userEmail: shown(text(body?.userEmail) ?? "") }
  }

  async session(credential: Credential): Promise<Session> {
    const res = await this.authorized(credential, `${credential.server}/api/ingest/session`, { method: "GET" })
    const body = await read(res)
    // Nothing of an answer that is not about this browser: it could end a pause.
    if (!body || body.deviceId !== credential.deviceId || !Array.isArray(body.browserDomains)) throw notMidiora()
    return {
      deviceId: credential.deviceId,
      deviceName: text(body.deviceName) ?? "",
      userEmail: text(body.userEmail) ?? "",
      userName: text(body.userName),
      browserDomains: usableDomains(body.browserDomains),
      paused: body.paused === true,
      pausedUntil: text(body.pausedUntil),
    }
  }

  /** Sends one batch. Throws "rejected" when the server refuses its content (the caller then sends item by item). */
  async send(credential: Credential, activities: ActivityRequest[]): Promise<{ accepted: number; duplicates: number; expired: number }> {
    const res = await this.authorized(credential, `${credential.server}/api/ingest/activities`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ activities }),
    })
    const body = await read(res)
    const count = (name: string) => (typeof body?.[name] === "number" ? body[name] : 0)
    // Midiora says of each block what it did with it. Without that nothing is known to have arrived.
    if (count("accepted") + count("duplicates") + count("expired") + count("paused") + count("excluded") <= 0) throw notMidiora()
    return { accepted: count("accepted"), duplicates: count("duplicates"), expired: count("expired") }
  }

  forgetToken(): void {
    this.token = null
  }

  /** Gives up what is being asked right now: someone who pauses or unpairs does not wait for a server that hangs. */
  abort(): void {
    this.stop.abort()
    this.stop = new AbortController()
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
    }
    // Refused blocks are thrown away, so only for what Midiora itself says about their content. Any other
    // answer (a hotel network, a proxy, a server being updated) leaves them waiting.
    if (res.status === 413) throw new ApiError("rejected", "Too much at once.")
    const why = res.status === 400 || res.status === 403 ? await reason(res) : null
    if (why) throw new ApiError("rejected", why)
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
    const body = await read(res)
    // Unpairing deletes everything, so only when Midiora says so in the words of its sign-in.
    if ((res.status === 400 || res.status === 401) && body?.error === "invalid_grant") {
      throw new ApiError("revoked", "This browser is no longer paired with Midiora. Pair it again.")
    }
    if (!res.ok) throw new ApiError("offline", `Midiora answered ${res.status}.`)
    const value = secret(body?.access_token)
    if (!value) throw notMidiora()
    const seconds = typeof body?.expires_in === "number" ? Math.min(body.expires_in, 3600) : 300
    this.token = { value, expires: this.now() + seconds * 1000, deviceId: credential.deviceId }
    return value
  }

  private async request(url: string, init: RequestInit): Promise<Response> {
    try {
      // No cookies, no redirects (a redirect could carry the secret elsewhere), no cache.
      return await this.fetchImpl(url, {
        ...init,
        credentials: "omit",
        redirect: "error",
        cache: "no-store",
        signal: AbortSignal.any([AbortSignal.timeout(20_000), this.stop.signal]),
      })
    } catch {
      throw new ApiError("offline", "Midiora cannot be reached.")
    }
  }
}

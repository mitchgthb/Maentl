import { ext, type Message, type Reply, type Status, type TodayItem, type TrackingStatus } from "./browser.ts"
import { ApiError, pauseRuns, MidioraApi, usableDomains, validateServer, webPause, type Credential } from "./core/api.ts"
import { browserName, emptyQueue, enqueue, pruneSent, removePending, syncOnce, toRequest, wholeQueue, type QueueState } from "./core/queue.ts"
import { describe, emptyState, observe, type Page, type TrackerState } from "./core/tracker.ts"
import { tr } from "./core/texts.ts"

// The background of the extension. It watches which tab is in front (only while a browser
// window has focus and the user is active), turns that into work blocks and sends them to
// Midiora. MV3 can stop this script at any moment, so all state lives in storage:
//   storage.session: the block being recorded right now
//   storage.local:   the device credential, the queue, pause, the firm's business sites
// Every change runs through one queue (serial) so two events never interleave.

const IDLE_SECONDS = 120
const APP = browserName(navigator.userAgent)
const api = new MidioraApi()

interface Local {
  credential?: Credential
  queue?: QueueState
  pausedUntil?: number | null // -1: until resumed
  webPausedUntil?: number | null // the same, set in the web app for all devices
  domains?: string[]
  lastSync?: number | null
  lastError?: string | null
  offline?: boolean
}

let chain: Promise<unknown> = Promise.resolve()
function serial<T>(work: () => Promise<T>): Promise<T> {
  const run = chain.then(work, work)
  chain = run.catch(() => undefined)
  return run
}

/** What was stored, without what is damaged: a wrong value must not stop every step after it. */
const load = async (): Promise<Local> => {
  const stored = (await ext.storage.local.get(null)) as Local
  const pause = (until: unknown) => (until === null || until === undefined ? null : typeof until === "number" ? until : -1) // unclear: paused
  return {
    ...stored,
    credential: wholeCredential(stored.credential),
    queue: wholeQueue(stored.queue),
    domains: usableDomains(stored.domains),
    pausedUntil: pause(stored.pausedUntil),
    webPausedUntil: pause(stored.webPausedUntil),
  }
}
function wholeCredential(c: Credential | undefined): Credential | undefined {
  if (!c || [c.server, c.tenantId, c.deviceId, c.deviceSecret, c.userEmail].some((v) => typeof v !== "string")) return undefined
  try { return validateServer(c.server) === c.server ? c : undefined } catch { return undefined }
}
const save = (patch: Partial<Local>) => ext.storage.local.set(patch as Record<string, unknown>)

const isPaused = (local: Local) => pauseRuns(local.pausedUntil) || pauseRuns(local.webPausedUntil)

function startOfToday(): number {
  const d = new Date()
  d.setHours(0, 0, 0, 0)
  return d.getTime()
}

function platformName(): string {
  const ua = navigator.userAgent
  if (/Windows/.test(ua)) return "Windows"
  if (/Mac OS X|Macintosh/.test(ua)) return "macOS"
  if (/CrOS/.test(ua)) return "ChromeOS"
  if (/Linux/.test(ua)) return "Linux"
  return "unknown"
}

/** The tab in front, or null when nothing may be recorded right now. */
async function frontPage(local: Local): Promise<Page | null> {
  if (!local.credential || isPaused(local)) return null
  if ((await ext.idle.queryState(IDLE_SECONDS)) !== "active") return null
  const win = await ext.windows.getLastFocused()
  if (!win.focused || win.incognito || win.id === undefined) return null
  const [tab] = await ext.tabs.query({ active: true, windowId: win.id })
  if (!tab) return null
  return { url: tab.url, title: tab.title, incognito: tab.incognito }
}

/** Looks at the tab in front and ends or starts a block. `stop`: end the current block (pause, unpair). */
async function step(stop = false): Promise<void> {
  const local = await load()
  const page = stop ? null : describe(await frontPage(local), local.domains ?? [])
  const stored = (await ext.storage.session.get("tracker")).tracker as TrackerState | undefined
  const { state, finished } = observe(stored ?? emptyState(), page, Date.now())
  await ext.storage.session.set({ tracker: state })
  if (finished.length > 0 && local.credential) {
    const deviceId = local.credential.deviceId
    const items = await Promise.all(finished.map((b) => toRequest(b, deviceId, APP)))
    await save({ queue: enqueue(local.queue ?? emptyQueue(), items) })
  }
}

/** Removes the credential and everything recorded: on unpair, and when the firm revoked this browser. */
async function forget(message: string | null, keepPermission = false): Promise<void> {
  const local = await load()
  api.forgetToken()
  await ext.storage.session.set({ tracker: emptyState() })
  await ext.storage.local.remove(["credential", "queue", "domains", "pausedUntil", "webPausedUntil", "lastSync", "offline"])
  await save({ lastError: message })
  if (local.credential && !keepPermission) {
    const origin = new URL(local.credential.server)
    await ext.permissions.remove({ origins: [`${origin.protocol}//${origin.hostname}/*`] }).catch(() => false)
  }
}

async function sync(): Promise<void> {
  let local = await load()
  if (!local.credential) return
  try {
    // Every round: a pause in the web app must stop this browser within a minute.
    const session = await api.session(local.credential)
    const wasPaused = isPaused(local)
    await save({ domains: session.browserDomains, webPausedUntil: webPause(session) })
    local = await load()
    if (isPaused(local) !== wasPaused) {
      await step() // ends the block that was running, or starts one
      local = await load()
    }
  } catch (error) {
    if (error instanceof ApiError && error.kind === "revoked") return forget(error.message)
    await save({ offline: true, lastError: error instanceof Error ? error.message : "Midiora cannot be reached." })
    return
  }

  if (!local.credential) return
  const result = await syncOnce(api, local.credential, pruneSent(local.queue ?? emptyQueue(), startOfToday()))
  if (result.outcome === "revoked") return forget(result.message ?? "This browser is no longer paired with Midiora.")
  const offline = result.outcome === "offline"
  await save({
    queue: result.queue,
    offline,
    lastSync: offline ? (local.lastSync ?? null) : Date.now(),
    lastError: offline ? (result.message ?? "Midiora cannot be reached.") : null,
  })
}

async function status(): Promise<Status> {
  const local = await load()
  const queue = local.queue ?? emptyQueue()
  const today = startOfToday()
  const item = (sent: boolean) => (r: QueueState["pending"][number]): TodayItem => ({
    contentHash: r.contentHash, title: r.title, reference: r.reference, startedAt: r.startedAt, endedAt: r.endedAt, sent,
  })
  const items = [...queue.pending.map(item(false)), ...queue.sent.map(item(true))]
    .filter((i) => Date.parse(i.startedAt) >= today)
    .sort((a, b) => b.startedAt.localeCompare(a.startedAt))

  let state: TrackingStatus = "tracking"
  if (!local.credential) state = "not-paired"
  else if (isPaused(local)) state = "paused"
  else if (local.offline) state = "offline"

  return {
    status: state,
    userEmail: local.credential?.userEmail ?? null,
    server: local.credential?.server ?? null,
    pausedUntil: pauseRuns(local.webPausedUntil) ? local.webPausedUntil! : pauseRuns(local.pausedUntil) ? local.pausedUntil! : null,
    pausedInWeb: pauseRuns(local.webPausedUntil),
    lastSync: local.lastSync ?? null,
    lastError: local.lastError ?? null,
    today: items,
    businessSites: local.domains ?? [],
  }
}

async function updateBadge(): Promise<void> {
  const s = await status()
  const badge: Record<TrackingStatus, [string, string, string]> = {
    "not-paired": ["!", "#b91c1c", tr("Midiora: not paired")],
    tracking: ["", "#15803d", tr("Midiora: recording business sites for {0}", s.userEmail ?? "")],
    paused: ["II", "#6b7280", tr("Midiora: paused")],
    offline: ["…", "#b45309", tr("Midiora: offline, activity is kept until Midiora can be reached")],
  }
  const [text, color, title] = badge[s.status]
  await ext.action.setBadgeText({ text })
  await ext.action.setBadgeBackgroundColor({ color })
  await ext.action.setTitle({ title })
}

/** A pairing waiting for the permission prompt; kept in memory only (storage.session), for 10 minutes. */
interface PendingPair {
  server: string
  code: string
  at: number
}
const PENDING_MS = 10 * 60_000

const sameCode = (a: string, b: string) => a.replace(/[\s-]/g, "").toUpperCase() === b.replace(/[\s-]/g, "").toUpperCase()
const hostPermission = (server: string) => {
  const origin = new URL(server)
  return { origins: [`${origin.protocol}//${origin.hostname}/*`] }
}

async function pair(serverInput: string, code: string): Promise<void> {
  const server = validateServer(serverInput)
  // Already done by the background after the permission prompt (the popup asks again when it is still open).
  const { pairedCode } = await ext.storage.session.get("pairedCode")
  if ((await load()).credential && typeof pairedCode === "string" && sameCode(pairedCode, code)) return

  if (!(await ext.permissions.contains(hostPermission(server)))) {
    throw new ApiError("invalid", "Allow the extension to reach this Midiora address, then try again.")
  }
  await ext.storage.session.remove("pendingPair")
  await forget(null, true)
  const credential = await api.enrol(server, code, `${APP} on ${platformName()}`, `${APP} ${ext.runtime.getManifest().version}`)
  const session = await api.session(credential)
  await save({ credential, queue: emptyQueue(), domains: session.browserDomains, lastError: null, offline: false, pausedUntil: null, webPausedUntil: webPause(session) })
  await ext.storage.session.set({ pairedCode: code })
}

/** The permission was just granted: finish a pairing the popup could not (it closed for the prompt). */
async function completePendingPair(): Promise<void> {
  const { pendingPair } = (await ext.storage.session.get("pendingPair")) as { pendingPair?: PendingPair }
  if (!pendingPair || Date.now() - pendingPair.at > PENDING_MS) return
  if (!(await ext.permissions.contains(hostPermission(pendingPair.server)))) return
  try {
    await pair(pendingPair.server, pendingPair.code)
    await step()
  } catch (error) {
    // Shown in the popup the next time it opens.
    await save({ lastError: error instanceof Error ? error.message : "Pairing failed." })
  } finally {
    await ext.storage.session.remove("pendingPair")
  }
}

async function handle(message: Message): Promise<void> {
  switch (message.type) {
    case "status":
      return
    case "pair":
      return pair(message.server, message.code).then(() => step())
    case "pair-pending": {
      const pending: PendingPair = { server: validateServer(message.server), code: message.code, at: Date.now() }
      return ext.storage.session.set({ pendingPair: pending })
    }
    case "pause": {
      await save({ pausedUntil: message.minutes === null ? -1 : Date.now() + message.minutes * 60_000 })
      return step(true)
    }
    case "resume":
      await save({ pausedUntil: null })
      return step()
    case "remove": {
      const local = await load()
      return save({ queue: removePending(local.queue ?? emptyQueue(), message.contentHash) })
    }
    case "unpair":
      await step(true)
      return forget(null)
    case "sync":
      await step()
      return sync()
  }
}

// ---------- wiring ----------

function run(work: () => Promise<void>): void {
  void serial(async () => {
    try {
      await work()
    } finally {
      await updateBadge().catch(() => undefined)
    }
  }).catch(() => undefined)
}

// One look is enough for all that happened before it. Without this a website that changes its title a
// thousand times a second makes a line of looks, and a click on Pause waits at the end of it.
let looking = false
function look(): void {
  if (looking) return
  looking = true
  run(() => {
    looking = false
    return step()
  })
}

ext.idle.setDetectionInterval(IDLE_SECONDS)
void ext.alarms.create("tick", { periodInMinutes: 1 })

ext.runtime.onInstalled.addListener(() => run(() => step()))
ext.runtime.onStartup.addListener(() => run(() => step()))
ext.alarms.onAlarm.addListener((alarm) => {
  if (alarm.name === "tick") run(async () => {
    await step()
    await sync()
  })
})
ext.tabs.onActivated.addListener(look)
ext.tabs.onUpdated.addListener((_id, change, tab) => {
  if (tab.active && (change.title !== undefined || change.url !== undefined)) look()
})
ext.windows.onFocusChanged.addListener(look)
ext.permissions.onAdded.addListener(() => run(() => completePendingPair()))
ext.idle.onStateChanged.addListener(look)

ext.runtime.onMessage.addListener((raw, _sender, sendResponse) => {
  const message = raw as Message
  if (message.type === "pause" || message.type === "unpair") api.abort() // it stays queued
  serial(async () => {
    let reply: Reply
    try {
      await handle(message)
      reply = { ok: true, status: await status() }
    } catch (error) {
      reply = { ok: false, error: error instanceof Error ? error.message : "Something went wrong.", status: await status() }
    }
    await updateBadge().catch(() => undefined)
    sendResponse(reply)
  }).catch(() => sendResponse({ ok: false, error: "Something went wrong." } satisfies Reply))
  return true // answers asynchronously
})

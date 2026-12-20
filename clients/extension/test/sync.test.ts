import assert from "node:assert/strict"
import { test } from "node:test"
import { ApiError, pauseRuns, MidioraApi, validateServer, webPause, type ActivityRequest, type Credential } from "../src/core/api.ts"
import { browserName, emptyQueue, enqueue, MAX_PENDING, pruneSent, removePending, syncOnce, toRequest } from "../src/core/queue.ts"

const credential: Credential = {
  server: "https://midiora.test",
  tenantId: "t1",
  deviceId: "d1",
  deviceSecret: "secret",
  userEmail: "alice@a.test",
}

/** A fake Midiora server: answers token and ingest calls, records what it got. */
function fakeServer(options: { refuse?: (a: ActivityRequest) => boolean; revoked?: boolean; down?: boolean } = {}) {
  const calls: { url: string; init: RequestInit }[] = []
  const batches: ActivityRequest[][] = []
  const fetchImpl = (async (input: string | URL | Request, init: RequestInit = {}) => {
    const url = String(input)
    calls.push({ url, init })
    if (options.down) throw new TypeError("network down")
    if (url.endsWith("/connect/token")) {
      return options.revoked
        ? new Response(JSON.stringify({ error: "invalid_grant" }), { status: 400 })
        : new Response(JSON.stringify({ access_token: "tok", expires_in: 900 }), { status: 200 })
    }
    if (url.endsWith("/api/ingest/activities")) {
      const { activities } = JSON.parse(String(init.body)) as { activities: ActivityRequest[] }
      if (activities.some((a) => options.refuse?.(a))) return new Response(JSON.stringify({ title: "Refused" }), { status: 400 })
      batches.push(activities)
      return new Response(JSON.stringify({ accepted: activities.length, duplicates: 0 }), { status: 200 })
    }
    return new Response("", { status: 404 })
  }) as typeof fetch
  return { api: new MidioraApi(fetchImpl), calls, batches }
}

const block = (title: string, startedAt = Date.UTC(2026, 11, 3, 9)) =>
  toRequest({ title, reference: null, signals: [], startedAt, endedAt: startedAt + 60_000 }, "d1", "Chrome")

test("server address: HTTPS, or plain HTTP only on this computer", () => {
  assert.equal(validateServer(" https://midiora.firm.nl/path "), "https://midiora.firm.nl")
  assert.equal(validateServer("http://localhost:8080"), "http://localhost:8080")
  assert.throws(() => validateServer("http://midiora.firm.nl"), ApiError)
  assert.throws(() => validateServer("https://u:p@midiora.firm.nl"), ApiError)
  assert.throws(() => validateServer("midiora"), ApiError)
})

test("a pause from the web app: until a time, until resumed, or none", () => {
  const now = Date.UTC(2026, 11, 3, 9)
  const hour = webPause({ paused: true, pausedUntil: "2026-12-03T10:00:00Z" })
  assert.equal(pauseRuns(hour, now), true)
  assert.equal(pauseRuns(hour, now + 3_600_000), false) // ends by itself, also without a connection
  assert.equal(pauseRuns(webPause({ paused: true, pausedUntil: null }), now), true)
  assert.equal(pauseRuns(webPause({ paused: false, pausedUntil: null }), now), false)
  assert.equal(pauseRuns(webPause({}), now), false) // a server that does not know pauses yet
})

test("browser name from the user agent", () => {
  assert.equal(browserName("Mozilla/5.0 ... Chrome/130.0 Safari/537.36 Edg/130.0"), "Edge")
  assert.equal(browserName("Mozilla/5.0 ... Gecko/20100101 Firefox/133.0"), "Firefox")
  assert.equal(browserName("Mozilla/5.0 ... Chrome/130.0 Safari/537.36"), "Chrome")
})

test("requests: UTC times, Browser source, a stable hash so resends are duplicates", async () => {
  const a = await block("Aangifte")
  const b = await block("Aangifte")
  assert.equal(a.source, "Browser")
  assert.match(a.startedAt, /Z$/)
  assert.match(a.contentHash, /^[0-9a-f]{64}$/)
  assert.equal(a.contentHash, b.contentHash)
  assert.notEqual(a.contentHash, (await block("Other")).contentHash)
  assert.equal(a.signals, null)
})

test("queue: capped while offline, sent kept only for today, removable before sending", async () => {
  const one = await block("one")
  let queue = enqueue(emptyQueue(), [one])
  assert.equal(removePending(queue, one.contentHash).pending.length, 0)

  const many = Array.from({ length: MAX_PENDING + 5 }, () => one)
  queue = enqueue(emptyQueue(), many)
  assert.equal(queue.pending.length, MAX_PENDING)

  const yesterday = await block("old", Date.UTC(2026, 11, 2, 9))
  const pruned = pruneSent({ pending: [], sent: [yesterday, one] }, Date.UTC(2026, 11, 3))
  assert.deepEqual(pruned.sent, [one])
})

test("sync sends in batches with a bearer token, no cookies and no redirects", async () => {
  const server = fakeServer()
  const items = await Promise.all(Array.from({ length: 450 }, (_, i) => block(`b${i}`, Date.UTC(2026, 11, 3, 9) + i * 60_000)))
  const result = await syncOnce(server.api, credential, { pending: items, sent: [] })
  assert.equal(result.outcome, "sent")
  assert.equal(result.sent, 450)
  assert.deepEqual(server.batches.map((b) => b.length), [200, 200, 50])
  assert.equal(result.queue.pending.length, 0)
  assert.equal(result.queue.sent.length, 450)

  const ingest = server.calls.find((c) => c.url.endsWith("/api/ingest/activities"))!
  assert.equal(new Headers(ingest.init.headers).get("Authorization"), "Bearer tok")
  assert.equal(ingest.init.credentials, "omit")
  assert.equal(ingest.init.redirect, "error")
  assert.equal(server.calls.filter((c) => c.url.endsWith("/connect/token")).length, 1) // token reused
})

test("a refused batch is retried block by block; only the bad block is dropped", async () => {
  const server = fakeServer({ refuse: (a) => a.title === "bad" })
  const items = [await block("good1", 1), await block("bad", 2), await block("good2", 3)]
  const result = await syncOnce(server.api, credential, { pending: items, sent: [] })
  assert.equal(result.outcome, "sent")
  assert.equal(result.sent, 2)
  assert.equal(result.dropped, 1)
  assert.equal(result.queue.pending.length, 0)
})

test("offline keeps everything; a revoked browser is reported", async () => {
  const items = [await block("a"), await block("b", 5)]
  const offline = await syncOnce(fakeServer({ down: true }).api, credential, { pending: items, sent: [] })
  assert.equal(offline.outcome, "offline")
  assert.equal(offline.queue.pending.length, 2)

  const revoked = await syncOnce(fakeServer({ revoked: true }).api, credential, { pending: items, sent: [] })
  assert.equal(revoked.outcome, "revoked")
})

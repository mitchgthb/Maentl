import assert from "node:assert/strict"
import { createServer } from "node:http"
import type { AddressInfo } from "node:net"
import { test } from "node:test"
import { ApiError, MidioraApi, pauseRuns, validateServer, webPause, type ActivityRequest, type Credential } from "../src/core/api.ts"
import { emptyQueue, syncOnce, toRequest } from "../src/core/queue.ts"
import { describe } from "../src/core/tracker.ts"

// Round 5 of the vulnerability plan: whoever answers in Midiora's place (a hostile server, a hotel network, a proxy),
// and web pages that choose their title and address. The real browsers are in test-browser.

const device = "7d1f4e0a-0000-4000-8000-000000000001"
const credential: Credential = { server: "https://midiora.test", tenantId: "7d1f4e0a-0000-4000-8000-000000000002", deviceId: device, deviceSecret: "secret", userEmail: "a@a.test" }
const block = (title = "Aangifte") => toRequest({ title, reference: "https://kvk.nl/", signals: [], startedAt: 1_000, endedAt: 9_000 }, device, "Chrome")
const good: Record<string, unknown> = {
  "/connect/token": { access_token: "token", expires_in: 900 },
  "/api/ingest/session": { deviceId: device, deviceName: "Chrome", userEmail: "a@a.test", userName: null, browserDomains: ["kvk.nl"], paused: false, pausedUntil: null },
  "/api/ingest/activities": { accepted: 1, duplicates: 0, expired: 0, paused: 0, excluded: 0 },
}

/** Midiora, but for one address someone else answers. */
const answering = (where: string, status: number, body: string) =>
  new MidioraApi((async (input: string | URL | Request) => {
    const path = new URL(String(input)).pathname
    const empty = status === 204
    return path === where ? new Response(empty ? null : body, { status }) : new Response(JSON.stringify(good[path]), { status: 200 })
  }) as typeof fetch)

const nonsense = [
  "", "null", "[]", "5", '"x"', "{}", "<html>Welcome to the hotel</html>", '{"title":5}', '{"title":{},"detail":[]}', '{"error":5}', '{"access_token":null}', '{"access_token":""}',
  '{"access_token":"a\\r\\nX-Evil: 1","expires_in":900}', '{"accepted":"x"}', '{"accepted":0}', `{"deviceId":"${device}","browserDomains":"kvk.nl"}`, "[".repeat(100_000),
]

for (const where of Object.keys(good))
  test(`a strange answer loses nothing and does not unpair: ${where}`, async () => {
    const problems: string[] = []
    const items = [await block("One"), await block("Two")]
    for (const body of nonsense)
      for (const status of [200, 204, 400, 401, 403, 404, 407, 409, 418, 429, 500, 503]) {
        const api = answering(where, status, body)
        const name = `${status} ${body.slice(0, 50)}`
        try {
          await api.session(credential)
          if (where.endsWith("session")) problems.push(`${name}: taken for a session`)
        } catch (e) {
          if (!(e instanceof ApiError)) problems.push(`${name}: session gave ${(e as Error).name}`)
          else if (e.kind === "revoked") problems.push(`${name}: unpaired by the session`)
        }
        const result = await syncOnce(api, credential, { ...emptyQueue(), pending: items })
        if (!where.endsWith("session") && (result.outcome !== "offline" || result.queue.pending.length !== 2)) problems.push(`${name}: ${result.outcome}, ${result.queue.pending.length} of 2 left`)
      }
    assert.equal(problems.length, 0, `${problems.length}:\n${problems.join("\n")}`)
  })

test("the list of sites of a hostile server stays within bounds", async () => {
  const browserDomains = [null, 5, "", "nl", ".", "a b.nl", "x".repeat(300) + ".nl", ...Array.from({ length: 5_000 }, (_, i) => `site${i}.nl`)]
  const session = await answering("/api/ingest/session", 200, JSON.stringify({ deviceId: device, browserDomains })).session(credential)
  assert.equal(session.browserDomains.length, 500)
  assert.equal(session.browserDomains[0], "site0.nl")
})

test("Midiora's own refusals still count", async () => {
  const items = [await block()]
  const refused = async (where: string, status: number, body: object) => syncOnce(answering(where, status, JSON.stringify(body)), credential, { ...emptyQueue(), pending: items })
  assert.equal((await refused("/connect/token", 400, { error: "invalid_grant", error_description: "Revoked." })).outcome, "revoked")
  assert.equal((await refused("/api/ingest/activities", 400, { title: "Signals must never contain a BSN." })).dropped, 1)
  assert.equal((await refused("/api/ingest/activities", 403, { title: "This device cannot send Browser activity." })).dropped, 1)
  assert.equal((await refused("/api/ingest/activities", 413, {})).dropped, 1)
})

test("nonsense when pairing is no pairing", async () => {
  for (const body of nonsense) await assert.rejects(answering("/api/devices/enrol", 200, body).enrol("https://midiora.test", "ABCD-EFGH", "Chrome", "Chrome"), ApiError, body.slice(0, 40))
})

test("the server's words are kept short and on one line", async () => {
  const title = `Call 0900-1234\r\n\u202E${"x".repeat(100_000)}`
  await assert.rejects(answering("/api/devices/enrol", 400, JSON.stringify({ title, detail: title })).enrol("https://midiora.test", "ABCD-EFGH", "Chrome", "Chrome"),
    (e: Error) => e.message.length <= 200 && !/[\p{Cc}\u202E]/u.test(e.message))
})

test("an answer without end does not fill the memory", async () => {
  let given = 0
  const server = createServer((_req, res) => {
    res.writeHead(200, { "Content-Type": "application/json" })
    const piece = Buffer.alloc(64 * 1024, "x")
    const more = () => {
      while (given < 200 * 1024 * 1024 && !res.destroyed) {
        given += piece.length
        if (!res.write(piece)) return void res.once("drain", more)
      }
      res.end()
    }
    more()
  })
  await new Promise<void>((done) => server.listen(0, "127.0.0.1", done))
  const address = `http://127.0.0.1:${(server.address() as AddressInfo).port}`
  try {
    await assert.rejects(new MidioraApi().session({ ...credential, server: address }), ApiError)
  } finally {
    server.closeAllConnections()
    server.close()
  }
  assert.ok(given < 20 * 1024 * 1024, `${given / 1048576} MB taken`)
})

test("a pause with an unclear end is still a pause", () => {
  for (const pausedUntil of ["", "soon", "2026-13-45", null, undefined])
    assert.ok(pauseRuns(webPause({ paused: true, pausedUntil })), String(pausedUntil))
})

for (const address of ["http://localhost.evil.test", "http://127.0.0.1.evil.test", "http://localhost@evil.test", "https://midiora.nl@evil.test", "https://midiora.nl\\@evil.test", "javascript:alert(1)", "file:///C:/x",
  "chrome://settings", "https://", "https://*/"])
  test(`misleading address: ${address}`, () => {
    let origin = ""
    try { origin = validateServer(address) } catch (e) { assert.ok(e instanceof ApiError) }
    // A backslash is a slash to a browser: then it must be the host that is seen first.
    assert.ok(origin === "" || origin === "https://midiora.nl", origin)
  })

// ---------- web pages ----------

const seen = (url: string, title: string) => describe({ url, title, incognito: false }, ["firm.nl"])!

test("a page without a title does not give away its query string", () => {
  // Browsers then show the address as the title, without https:// and sometimes without www.
  for (const title of ["https://www.firm.nl/reset?token=geheim#geheim", "www.firm.nl/reset?token=geheim#geheim", "firm.nl/reset?token=geheim", "firm.nl/reset#geheim", "www.firm.nl/reset?token=geheim..."])
    assert.ok(!JSON.stringify(seen("https://www.firm.nl/reset?token=geheim#geheim", title)).includes("geheim"), title)
  assert.equal(seen("https://firm.nl/x?q=1", "Is dit betaald? #12").title, "Is dit betaald? #12")
})

test("a BSN cannot be hidden from the check", () => {
  for (const title of ["1112\u200B22333", "111\u00AD222333".replace("\u00AD", "\u2060"), "111222333"]) assert.ok(!seen("https://firm.nl/", title).title!.replace(/[^0-9]/g, "").includes("111222333"), title)
  for (const path of ["111222333", "1112%2022%20333", "1112%E2%80%8B22333"]) assert.ok(!decodeURIComponent(seen(`https://firm.nl/${path}`, "x").reference!).replace(/[^0-9]/g, "").includes("111222333"), path)
})

test("strange titles become text the server accepts", async () => {
  // Half a character (an emoji cut in two) is refused by the server's JSON reader, with everything sent along with it.
  for (const title of ["\uD800", "a\uDC00b", `${"x".repeat(499)}😀`, "a\0b", "a\r\nb", "\u202Egpj.exe", "\u200B", "\uFFFE"]) {
    const page = seen("https://firm.nl/", title)
    const request: ActivityRequest = await toRequest({ ...page, startedAt: 0, endedAt: 5_000 }, device, "Chrome")
    assert.ok(request.title === null || (request.title.isWellFormed() && request.title.length <= 500 && !/[\p{Cc}\u200B-\u200F\u202A-\u202E]/u.test(request.title)), JSON.stringify(request.title))
  }
})

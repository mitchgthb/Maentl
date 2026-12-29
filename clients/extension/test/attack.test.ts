import assert from "node:assert/strict"
import { test } from "node:test"
import type { Status } from "../src/browser.ts"
import { ApiError, MidioraApi, webPause } from "../src/core/api.ts"
import { emptyQueue, enqueue, pruneSent, removePending, syncOnce, toRequest } from "../src/core/queue.ts"
import { isBusinessSite, pageAddress } from "../src/core/sites.ts"
import { describe, emptyState, observe } from "../src/core/tracker.ts"

// Round 3 of the vulnerability plan. The extension reads titles and addresses of any website, and answers of
// the server: neither may run as code in the popup, or change what every object in JavaScript has.

const code = `"'><img src=x onerror=hit(1)><script>hit(2)</script>`
const names = ["__proto__", "constructor", "prototype", "toString", "hasOwnProperty"]
const clean = () => {
  assert.equal(({} as Record<string, unknown>).polluted, undefined)
  assert.deepEqual(Object.keys(Object.prototype), [])
}

/** The JSON of a value, with __proto__ and constructor.prototype added to every object in it. */
const spoil = (value: unknown): string =>
  Array.isArray(value)
    ? `[${value.map(spoil).join(",")}]`
    : value !== null && typeof value === "object"
      ? `{"__proto__":{"polluted":"yes"},"constructor":{"prototype":{"polluted":"yes"}}${Object.entries(value).map(([k, v]) => `,${JSON.stringify(k)}:${spoil(v)}`).join("")}}`
      : JSON.stringify(value)

test("the check itself: a careless merge does pollute", () => {
  const merge = (into: Record<string, unknown>, from: Record<string, unknown>) => {
    for (const key of Object.keys(from))
      if (typeof from[key] === "object") merge(into[key] as Record<string, unknown>, from[key] as Record<string, unknown>)
      else into[key] = from[key]
  }
  merge({}, JSON.parse('{"__proto__":{"polluted":"yes"}}') as Record<string, unknown>)
  assert.equal(({} as Record<string, unknown>).polluted, "yes")
  delete (Object.prototype as Record<string, unknown>).polluted
  clean()
})

test("answers of the server do not change every object", async () => {
  const answer = (body: unknown, status = 200) => new Response(spoil(body), { status })
  let refuse = false
  const api = new MidioraApi((async (input: string | URL | Request) => {
    const url = String(input)
    if (url.endsWith("/enrol")) return answer({ tenantId: "t", deviceId: "d", deviceSecret: "s", userEmail: "a@a.test" })
    if (url.endsWith("/token")) return answer({ access_token: "tok", expires_in: 900 })
    if (url.endsWith("/session")) return answer({ deviceId: "d", browserDomains: [...names, "kvk.nl"], paused: true, pausedUntil: null })
    return refuse ? answer({ title: code, detail: code }, 400) : answer({ accepted: 1, duplicates: 0 })
  }) as typeof fetch)

  const credential = await api.enrol("https://midiora.test", "ABCD-EFGH", "Chrome", "Chrome")
  assert.deepEqual(Object.keys(credential).sort(), ["deviceId", "deviceSecret", "server", "tenantId", "userEmail"])
  const session = await api.session(credential)
  assert.equal(webPause(session), -1)
  const stored = { ...{ domains: [] as string[] }, ...{ domains: session.browserDomains, webPausedUntil: webPause(session) } }
  assert.equal(isBusinessSite("www.kvk.nl", stored.domains), true)

  const items = await Promise.all(names.map((title, i) =>
    toRequest({ title, reference: `https://kvk.nl/${title}`, signals: names, startedAt: i * 60_000, endedAt: i * 60_000 + 5_000 }, "d", "Chrome")))
  const queue = enqueue(emptyQueue(), items)
  assert.equal((await syncOnce(api, credential, queue)).sent, names.length)
  refuse = true
  assert.equal((await syncOnce(api, credential, queue)).dropped, names.length)
  for (const name of names) assert.equal(removePending(pruneSent(queue, 0), name).pending.length, names.length)
  await assert.rejects(api.send(credential, items), ApiError)
  clean()
})

test("titles and addresses of websites do not change every object", () => {
  let state = emptyState()
  let now = 0
  for (const name of [...names, code])
    for (const url of [`https://kvk.nl/${name}?${name}[polluted]=yes#${name}.polluted=yes`, `https://${name}/`, `https://kvk.nl/${encodeURIComponent(name)}`]) {
      const page = describe({ url, title: `${name} KvK 12345678 ${name}@kvk.nl ${name}:x`, incognito: false }, ["kvk.nl"])
      if (page?.reference) assert.ok(!page.reference.includes("polluted"))
      state = observe(state, page, (now += 5_000)).state
    }
  clean()
})

for (const url of ["javascript:hit(1)", "data:text/html,<script>hit(1)</script>", "file:///C:/secret.txt", "chrome://settings", "view-source:https://kvk.nl", "blob:https://kvk.nl/x", "about:blank"])
  test(`is no web page: ${url}`, () => assert.equal(pageAddress(url), null))

// A stand-in for the page of the popup that notes every property that is set.
class FakeElement {
  children: unknown[] = []
  append(...added: unknown[]) { this.children.push(...added) }
  replaceChildren(...added: unknown[]) { this.children = added }
  addEventListener() {}
}

test("the popup shows titles, addresses and messages as text", async () => {
  const set = new Map<string, unknown[]>()
  const make = () => new Proxy(new FakeElement(), {
    set(target, key, value) {
      set.set(String(key), [...(set.get(String(key)) ?? []), value])
      return Reflect.set(target, key, value)
    },
    get(target, key) {
      if (key in target || typeof key === "symbol") return Reflect.get(target, key) as unknown
      throw new Error(`The popup uses "${key}": is that safe with text of others?`)
    },
  })
  const root = make()
  const at = new Date().toISOString()
  const status: Status = {
    status: "tracking", userEmail: code, server: "https://midiora.test", pausedUntil: null, pausedInWeb: false, lastSync: null, lastError: code, businessSites: [code],
    today: [false, true].map((sent) => ({ contentHash: code, title: code, reference: code, startedAt: at, endedAt: at, sent })),
  }
  let reply: unknown = { ok: true, status }
  const globals = globalThis as Record<string, unknown>
  globals.document = { getElementById: () => root, createElement: make }
  globals.chrome = { runtime: { sendMessage: () => Promise.resolve(reply) } }
  await import("../src/popup.ts")
  await new Promise((done) => setTimeout(done, 50))
  assert.ok(set.get("textContent")?.includes(code), "the title was not shown at all")

  reply = { ok: true, status: { ...status, status: "not-paired" } }
  await import(`../src/popup.ts?again=${Date.now()}`)
  await new Promise((done) => setTimeout(done, 50))

  // Only these may hold text of others. Anything else (innerHTML, srcdoc, style, ...) needs a look first.
  const holdsCode = [...set].filter(([, values]) => values.some((v) => String(v).includes("onerror"))).map(([key]) => key)
  assert.deepEqual(holdsCode.sort(), ["textContent", "title"])
  for (const href of set.get("href") ?? []) assert.match(String(href), /^(https:\/\/midiora\.test|#)$/)
})

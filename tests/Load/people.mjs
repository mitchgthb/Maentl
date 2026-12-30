// Two firms of 100 people, all at the same time (scripts/load-test.ps1).
import { createHmac, randomUUID } from "node:crypto"
import http from "node:http"

const password = process.env.LOAD_PASSWORD, size = +(process.argv[2] ?? 100) // people per firm
const sleep = (ms) => new Promise((done) => setTimeout(done, ms))
const wrong = new Map()
const fail = (what) => wrong.set(what, (wrong.get(what) ?? 0) + 1)
const check = (ok, what) => { console.log(`  ${ok ? "ok   " : "WRONG"} ${what}`); if (!ok) fail(what) }
let times = new Map(), traffic = 0

const day = (back = 0) => new Date(Date.now() - back * 86_400_000).toISOString().slice(0, 10)

/** One request. Every answer is looked through for things of somebody else. */
function call(who, method, path, body, { own = false, allow = [], address = who.address } = {}) {
  const started = performance.now(), sent = body === undefined ? undefined : typeof body === "string" ? body : JSON.stringify(body)
  return new Promise((done, broken) => {
    const req = http.request({
      host: "127.0.0.1", port: 8080, method, path, localAddress: address, agent: who.agent,
      headers: { Host: "localhost:8080", "X-CSRF": "1", ...(who.cookie ? { Cookie: who.cookie } : {}), ...(who.bearer ? { Authorization: `Bearer ${who.bearer}` } : {}),
        ...(sent === undefined ? {} : { "Content-Type": typeof body === "string" ? "application/x-www-form-urlencoded" : "application/json", "Content-Length": Buffer.byteLength(sent) }) },
    }, (res) => {
      const parts = []
      res.on("data", (part) => parts.push(part)).on("error", broken).on("end", () => {
        const text = Buffer.concat(parts).toString(), name = `${method} ${path.split("?")[0].replace(/[0-9a-f-]{36}/, "{id}")}`
        traffic += text.length
        if (!times.has(name)) times.set(name, [])
        times.get(name).push([performance.now() - started, text.length, started])
        const cookies = (res.headers["set-cookie"] ?? []).map((c) => c.split(";")[0]).filter((c) => !c.endsWith("="))
        if (cookies.length) who.cookie = cookies.join("; ")
        for (const [, firm, n] of text.matchAll(/(?:<|\\u003C)([AB])(\d*)(?:>|\\u003E)/g))
          if (firm !== who.firm || (own && n && +n !== who.n)) fail(`${name} gave something of somebody else`)
        if (res.statusCode >= 300 && !allow.includes(res.statusCode)) { fail(`${name}: ${res.statusCode} ${text.slice(0, 120)}`); return done(null) }
        done(allow.length ? res.statusCode : text ? JSON.parse(text) : null)
      })
    })
    req.on("error", (e) => { fail(`${method} ${path.split("?")[0]}: ${e.code ?? e.message}`); done(null) })
    req.end(sent)
  })
}

function report(title, seconds) {
  const all = [...times.values()].flat().map(([ms]) => ms), at = (list, part) => Math.round([...list].sort((a, b) => a - b)[Math.min(list.length - 1, Math.floor(list.length * part))])
  console.log(`\n  ${title}: ${all.length} requests, ${Math.round(all.length / seconds)} a second, ${(traffic / 1e6).toFixed(0)} MB. Half within ${at(all, 0.5)} ms, 95% within ${at(all, 0.95)} ms, slowest ${at(all, 1)} ms`)
  for (const [name, list] of [...times].sort((a, b) => at(b[1].map((x) => x[0]), 0.95) - at(a[1].map((x) => x[0]), 0.95)).slice(0, 12)) {
    const ms = list.map((x) => x[0])
    console.log(`    ${String(at(ms, 0.5)).padStart(6)} ${String(at(ms, 0.95)).padStart(6)} ${String(at(ms, 1)).padStart(6)} ms ${String(ms.length).padStart(6)}x ${String(Math.round(list.reduce((s, x) => s + x[1], 0) / list.length / 1024)).padStart(5)} kB  ${name}`)
  }
  if (seconds > 20) {
    const first = Math.min(...[...times.values()].flat().map((x) => x[2])), parts = []
    for (const [ms, , started] of [...times.values()].flat()) (parts[Math.floor((started - first) / 5000)] ??= []).push(ms)
    console.log(`    95% within, per 5 seconds: ${parts.map((p) => at(p, 0.95)).join(" ")} ms`)
  }
  times = new Map()
  traffic = 0
  return { p95: at(all, 0.95), max: at(all, 1) }
}
async function timed(title, work) { times = new Map(); traffic = 0; const start = performance.now(); await work(); return report(title, (performance.now() - start) / 1000) }

async function code(who) {
  let step
  while ((step = Math.floor(Date.now() / 30_000)) === who.step) await sleep(250)
  who.step = step
  const bits = [...who.key].map((c) => "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".indexOf(c).toString(2).padStart(5, "0")).join("")
  const count = Buffer.alloc(8)
  count.writeBigUInt64BE(BigInt(step))
  const mac = createHmac("sha1", Buffer.from(bits.match(/.{8}/g).map((b) => parseInt(b, 2)))).update(count).digest()
  return String((mac.readUInt32BE(mac[19] & 15) & 0x7fffffff) % 1_000_000).padStart(6, "0")
}

const people = ["A", "B"].flatMap((firm, f) => Array.from({ length: size }, (_, i) => ({
  firm, n: i + 1, email: `${firm.toLowerCase()}${i + 1}@load.example`, address: `127.0.${f + 1}.${i + 1}`, saved: [], sent: 0, heard: 0,
  agent: new http.Agent({ keepAlive: true, maxSockets: 6 }), // as a browser
})))
const everyone = (work, list = people) => Promise.all(list.map(work))

/** The live updates of one browser tab. */
function listen(who) {
  const socket = new WebSocket("ws://localhost:8080/hubs/work", { headers: { Cookie: who.cookie, Origin: "http://localhost:8080" } })
  socket.onopen = () => socket.send('{"protocol":"json","version":1}\u001e')
  socket.onmessage = (m) => { if (String(m.data).includes("activityChanged")) who.heard++ }
  socket.onclose = () => { if (!who.stopped) fail("a live connection was closed") }
  socket.onerror = () => {}
  who.socket = socket
}

/** What the tray app sends every minute. */
async function send(who) {
  const at = Date.now() - 3 * 3_600_000 + who.sent * 60_000
  const activities = [{ source: "Desktop", startedAt: new Date(at).toISOString(), endedAt: new Date(at + 50_000).toISOString(), app: "EXCEL.EXE", title: `Client ${1 + who.n} B.V. <${who.firm}${who.n}> ${randomUUID()}`, signals: [] }]
  who.sent++
  const answer = await call(who.device, "POST", "/api/ingest/activities", { activities })
  if (answer && answer.accepted !== 1) fail("the tray app sent something that was not accepted")
}

const get = (who, own, ...paths) => Promise.all(paths.map((p) => call(who, "GET", p, undefined, { own })))
const pages = {
  inbox: async (who) => { await call(who, "POST", `/api/suggestions/build?day=${day()}`, undefined, { own: true }); await get(who, true, `/api/suggestions?day=${day()}`, "/api/time-entries/todo", "/bff/user") },
  time: (who) => get(who, true, `/api/time-entries?from=${day(6)}&to=${day()}`, "/api/time-entries/returned", "/api/time-entries/todo"),
  dossiers: (who) => get(who, false, "/api/dossiers", "/api/service-types"),
  clients: (who) => get(who, false, "/api/clients?search=client%20" + who.n),
  mine: (who) => get(who, true, `/api/activities?from=${day()}T00:00:00Z&to=${day()}T23:59:59Z`, `/api/my-accuracy?from=${day(30)}&to=${day()}`, "/api/devices"),
  book: async (who) => {
    const files = who.files ??= (await call(who, "GET", `/api/dossiers?search=Client%20${who.n}%20`)) ?? []
    if (!files.length) return fail("no dossier found to book on")
    const made = await call(who, "POST", "/api/time-entries", { dossierId: files[0].id, workDate: day(), actualMinutes: 15, chargeBasis: "Hourly", isBillable: true, description: `Booked <${who.firm}${who.n}>` })
    if (!made) return
    who.saved.push(made.id)
    await call(who, "POST", `/api/time-entries/${made.id}/confirm`)
  },
  approve: (who) => get(who, false, "/api/time-entries/colleagues", `/api/time-entries/team-week?day=${day()}`, `/api/time-entries/firm?from=${day(13)}&to=${day()}`),
  overview: (who) => get(who, false, `/api/time-entries/firm-overview?from=${day(120)}&to=${day()}`),
  admin: (who) => get(who, false, "/api/users", "/api/teams", "/api/audit", "/api/audit/verification", "/api/devices/firm"),
}
const daily = ["inbox", "inbox", "time", "book", "dossiers", "clients", "mine"]
const menu = (who) => who.n === 1 ? [...daily, "approve", "overview", "admin"] : who.n <= 11 ? [...daily, "approve", "approve"] : daily

for (let i = 0; ; i++) {
  const up = await new Promise((done) => http.get({ host: "127.0.0.1", port: 8080, path: "/bff/user", headers: { Host: "localhost" } }, (r) => { r.resume(); done(true) }).on("error", () => done(false)))
  if (up) break
  if (i > 240) throw new Error("Midiora does not start.")
  await sleep(250)
}

console.log("\nEveryone gets an authenticator app and a tray app")
await timed("Setting up everyone at once", () => everyone(async (who) => {
  await call(who, "POST", "/bff/login", { email: who.email, password })
  who.key = (await call(who, "GET", "/bff/mfa/setup")).sharedKey
  await call(who, "POST", "/bff/mfa/enable", { code: await code(who) })
  const device = await call({ ...who, cookie: undefined }, "POST", "/api/devices/enrol", { code: (await call(who, "POST", "/api/devices/enrolment-codes")).code, name: "Laptop", kind: "Desktop" })
  const form = new URLSearchParams({ grant_type: "urn:midiora:params:oauth:grant-type:device_credential", client_id: "maentl-desktop", tenant_id: device.tenantId, device_id: device.deviceId, device_secret: device.deviceSecret }).toString()
  who.device = { firm: who.firm, n: who.n, address: who.address, agent: who.agent }
  who.device.bearer = (await call(who.device, "POST", "/connect/token", form)).access_token
}))

console.log("\nNine o'clock: an office of 100 people behind one connection signs in, all within half a minute")
const office = people.filter((p) => p.firm === "A")
let refused = 0
await timed("Signing in", () => everyone(async (who) => {
  delete who.cookie
  await sleep(Math.random() * 250 * size)
  const from = { address: "127.0.9.9", allow: [200, 429] }
  who.agent = new http.Agent({ keepAlive: true, maxSockets: 6 })
  for (let tries = 0; ; tries++) {
    if (await call(who, "POST", "/bff/login", { email: who.email, password }, from) === 200 && await call(who, "POST", "/bff/login/mfa", { code: await code(who) }, from) === 200) break
    refused++
    if (tries > 30) { fail("someone cannot sign in"); break }
    await sleep(5000)
  }
}, office))
check(refused === 0, `everyone in the office can sign in (${refused} times refused because of too many)`)

await everyone(listen)
await sleep(1500)
console.log("\nA minute of work: 200 people, each a new page every 20 seconds, with the tray app sending every 15")
const workFor = (seconds) => { const until = Date.now() + seconds * 1000; return everyone((who) => Promise.all([
  (async () => { await sleep(Math.random() * 20_000); while (Date.now() < until) { const list = menu(who); await pages[list[Math.floor(Math.random() * list.length)]](who); await sleep(10_000 + Math.random() * 20_000) } })(),
  (async () => { await sleep(Math.random() * 15_000); while (Date.now() < until) { await send(who); await sleep(15_000) } })(),
])) }
// The first seconds after a start are slower: the server still has to compile and the database to plan. Shown, not judged.
await timed("Just started", () => workFor(10))
const work = await timed("Working", () => workFor(50))
check(work.p95 < 1000, "95% of the answers within a second")

console.log("\nAll 200 at the same moment, three times")
const burst = await timed("At the same moment", async () => { for (let i = 0; i < 3; i++) await everyone((who) => Promise.all([pages.inbox(who), pages.time(who), pages.book(who), send(who)])) })
check(burst.max < 30_000, "that is 2,000 requests in one moment: slow, but everyone gets an answer within 30 seconds")

console.log("\nHeavy pages, one at a time")
times = new Map()
for (let i = 0; i < 3; i++) for (const page of ["overview", "admin", "approve", "dossiers", "inbox", "time", "clients", "mine", "book"]) await pages[page](people[0])
report("Alone", 1)

console.log("\nWhat is left of it")
await sleep(1000)
let same = 0, all = 0
await everyone(async (who) => {
  const booked = (await call(who, "GET", `/api/time-entries?from=${day()}&to=${day()}`, undefined, { own: true })) ?? []
  const seen = (await call(who, "GET", `/api/activities?from=${day(1)}T00:00:00Z&to=${day()}T23:59:59Z`, undefined, { own: true })) ?? []
  if (booked.map((b) => b.id).sort().join() === [...who.saved].sort().join() && seen.filter((a) => a.title.split("> ")[1]).length === who.sent) same++
  else if (all < 3) console.log(`    ${who.email}: ${booked.length} of ${who.saved.length} bookings, ${seen.filter((a) => a.title.split("> ")[1]).length} of ${who.sent} blocks`)
  if (who.heard > 0) all++
})
check(same === people.length, `every booking and every captured block is there, once (${same} of ${people.length} people)`)
check(all === people.length, `the live updates reached everyone (${all} of ${people.length})`)
for (const who of [people[0], people[size]]) { const log = await call(who, "GET", "/api/audit/verification"); check(log?.valid, `the audit log of firm ${who.firm} is whole (${log?.events} events)`) }

for (const who of people) { who.stopped = true; who.socket.close() }
console.log()
for (const [what, count] of [...wrong].slice(0, 25)) console.log(`WRONG ${count}x ${what}`)
process.exit(wrong.size ? 1 : 0)

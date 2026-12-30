// The people in the practice of a restore (scripts/restore-test.ps1): before the backup, after it, and after the restore.
import { createHmac } from "node:crypto"
import { readFileSync, writeFileSync } from "node:fs"

const api = "http://localhost:8080", password = process.env.PRACTICE_PASSWORD, phase = process.argv[2]
const sleep = (ms) => new Promise((done) => setTimeout(done, ms))
const wrong = []
const check = (ok, what) => { console.log(`  ${ok ? "ok   " : "WRONG"} ${what}`); if (!ok) wrong.push(what) }

async function call(who, method, path, body, expected = 200) {
  const res = await fetch(api + path, {
    method, headers: { "X-CSRF": "1", ...(who.cookie ? { Cookie: who.cookie } : {}), ...(who.bearer ? { Authorization: `Bearer ${who.bearer}` } : {}), ...(body === undefined ? {} : { "Content-Type": "application/json" }) },
    body: body === undefined ? undefined : JSON.stringify(body),
  })
  const cookies = res.headers.getSetCookie().map((c) => c.split(";")[0]).filter((c) => !c.endsWith("="))
  if (cookies.length) who.cookie = cookies.join("; ")
  const text = await res.text()
  if (expected && Math.floor(res.status / 100) !== Math.floor(expected / 100)) throw new Error(`${who.email ?? "device"}: ${method} ${path} ${res.status} ${text.slice(0, 300)}`)
  return expected ? (text ? JSON.parse(text) : null) : res.status
}

// Each code works once, also for a code from before the backup.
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

const day = (back = 0) => new Date(Date.now() - back * 86_400_000).toISOString().slice(0, 10)
const token = async (device) => {
  const res = await fetch(`${api}/connect/token`, { method: "POST", body: new URLSearchParams({
    grant_type: "urn:midiora:params:oauth:grant-type:device_credential", client_id: "maentl-desktop", tenant_id: device.tenantId, device_id: device.deviceId, device_secret: device.deviceSecret }) })
  return res.ok ? (await res.json()).access_token : null
}
const block = (minutesAgo, title) => ({ source: "Desktop", startedAt: new Date(Date.now() - minutesAgo * 60_000).toISOString(), endedAt: new Date(Date.now() - (minutesAgo - 20) * 60_000).toISOString(), app: "EXCEL.EXE", title, signals: ["client:1001"] })

/** Everything the two see on their screens. */
async function screens({ petra, alice, day: on }) {
  const seen = {}
  for (const path of ["/api/clients", "/api/dossiers", "/api/service-types", `/api/activities?from=${on}T00:00:00Z&to=${on}T23:59:59Z`, `/api/suggestions?day=${on}`, `/api/time-entries?from=${day(300)}&to=${on}`, "/api/devices"])
    seen["alice " + path] = await call(alice, "GET", path, undefined, 0) === 200 ? await call(alice, "GET", path) : "refused"
  for (const path of ["/api/users", "/api/teams", "/api/firm/settings", "/api/devices/firm"])
    seen["petra " + path] = await call(petra, "GET", path, undefined, 0) === 200 ? await call(petra, "GET", path) : "refused"
  return seen
}

for (let i = 0; (await fetch(api + "/bff/user").then((r) => r.status, () => 0)) === 0; i++) {
  if (i > 240) throw new Error("Midiora does not start.")
  await sleep(250)
}

if (phase === "before") {
  const people = { petra: { email: "petra@firm-a.example" }, alice: { email: "alice@firm-a.example" } }
  for (const who of Object.values(people)) {
    await call(who, "POST", "/bff/login", { email: who.email, password })
    who.key = (await call(who, "GET", "/bff/mfa/setup")).sharedKey
    who.codes = (await call(who, "POST", "/bff/mfa/enable", { code: await code(who) })).recoveryCodes
  }
  const { petra, alice } = people
  const pair = async () => call({}, "POST", "/api/devices/enrol", { code: (await call(alice, "POST", "/api/devices/enrolment-codes")).code, name: "Laptop", kind: "Desktop" })
  const [device, stolen] = [await pair(), await pair()]
  await call({ bearer: await token(device) }, "POST", "/api/ingest/activities", { activities: [block(200, "Jansen IB 2025.xlsx"), block(100, "Café Zoë – begroting €.xlsx")] })
  await call(alice, "POST", `/api/suggestions/build?day=${day()}`)
  const service = (await call(alice, "GET", "/api/service-types")).find((s) => !s.isInternal).id
  const client = (await call(alice, "GET", "/api/clients"))[0].id
  const dossier = (await call(alice, "GET", "/api/dossiers"))[0]?.id ?? (await call(petra, "POST", "/api/dossiers", { clientId: client, serviceTypeId: service, taxYear: 2025, chargeBasis: "Hourly", status: "InProgress" })).id
  const entry = { dossierId: dossier, workDate: day(), actualMinutes: 45, chargeBasis: "Hourly", isBillable: true, description: "Vóór de back-up" }
  for (const confirm of [true, false]) {
    const { id } = await call(alice, "POST", "/api/time-entries", entry)
    if (confirm) await call(alice, "POST", `/api/time-entries/${id}/confirm`)
  }
  await call(petra, "POST", "/api/teams", { name: "Before the backup", members: [] })
  const state = { ...people, device, stolen, entry, day: day() }
  state.screens = await screens(state)
  if (Object.values(state.screens).includes("refused")) throw new Error("A page was refused: " + Object.keys(state.screens).filter((k) => state.screens[k] === "refused"))
  writeFileSync("/out/people.json", JSON.stringify(state))
}

if (phase === "later") {
  const state = JSON.parse(readFileSync("/out/people.json", "utf8"))
  const { petra, alice } = state
  await call(petra, "POST", "/api/teams", { name: "After the backup", members: [] })
  await call(alice, "POST", `/api/time-entries`, { ...state.entry, description: "Na de back-up" })
  await call({ cookie: alice.cookie }, "POST", "/bff/logout")
  check(await call({ cookie: alice.cookie }, "GET", "/api/devices", undefined, 0) === 401, "a session that was signed out is over")
  const written = async () => { const v = await call(petra, "GET", "/api/audit/verification"); return v.valid && v.anchoredEvents === v.events }
  for (let i = 0; i < 60 && !(await written()); i++) await sleep(500)
  check(await written(), "the audit log was written down outside the database, after the backup")
}

if (phase === "after") {
  const state = JSON.parse(readFileSync("/out/people.json", "utf8"))
  const { petra, alice } = state
  for (const who of [petra, alice]) check(await call({ cookie: who.cookie }, "GET", "/api/clients", undefined, 0) === 401, `the old session of ${who.email} does not come back to life`)
  for (const who of [petra, alice]) {
    delete who.cookie
    await call(who, "POST", "/bff/login", { email: who.email, password })
    check(await call(who, "POST", "/bff/login/mfa", { code: await code(who) }, 0) === 200, `${who.email} signs in with the same password and the same authenticator app`)
  }
  const now = await screens(state)
  for (const [page, was] of Object.entries(state.screens)) check(JSON.stringify(now[page]) === JSON.stringify(was), `the same on the screen: ${page.split("?")[0]}`)
  const log = await call(petra, "GET", "/api/audit/verification")
  check(log.valid, `the audit log is complete and unchanged (${log.events} events${log.firstBroken ? `, broken from ${log.firstBroken}` : ""})`)
  const events = await call(petra, "GET", `/api/audit?From=${day(1)}&To=${day()}&EntityType=Restore`)
  check(JSON.stringify(events).includes("LostEvents"), "the firm sees in its audit log that there was a restore")
  const bearer = await token(state.device)
  check(!!bearer, "the tray app connects with the secret it had")
  if (bearer) check((await call({ bearer }, "POST", "/api/ingest/activities", { activities: [block(50, "After the restore.xlsx")] })).accepted === 1, "and sends new activity")
  const made = await call(alice, "POST", "/api/time-entries", { ...state.entry, description: "Na de restore" })
  await call(alice, "POST", `/api/time-entries/${made.id}/confirm`)
  check((await call(petra, "POST", "/api/teams", { name: "After the restore", members: [] })).name === "After the restore", "people work on: new time, a new team")
  await sleep(3000)
  check((await call(petra, "GET", "/api/audit/verification")).valid, "the audit log goes on without a gap")
}
if (wrong.length) process.exit(1)

// Fills the demo the way people do: signed in with a second factor, through the same API as the web app, the tray app
// and the extension. So there is no back door for the demo in Midiora, and nothing here works without the passwords.
//   node fill.mjs firm | week | codes | wait
import { createHash, createHmac } from "node:crypto"
import { existsSync, readFileSync, writeFileSync } from "node:fs"
import http from "node:http"
import { clients, dayOf, documents, extra, internal, openDay, people, returned, services, starts, team, texts, yearOf } from "./firm.mjs"

const origin = new URL(process.env.DEMO_ORIGIN), password = process.env.DEMO_PASSWORD, phase = process.argv[2]
const state = "/state/people.json"
const sleep = (ms) => new Promise((done) => setTimeout(done, ms))
const mail = (id) => `${id}@zonnedauw.example`

/** Straight to the API, as the proxy would pass it on. */
function send(method, path, headers, body) {
  return new Promise((resolve, reject) => {
    const req = http.request({ host: "api", port: 8080, method, path, timeout: 60_000,
      headers: { Host: origin.host, "X-Forwarded-Proto": origin.protocol.slice(0, -1), "X-Forwarded-For": "192.0.2.10", ...headers, ...(body === undefined ? {} : { "Content-Length": Buffer.byteLength(body) }) } }, (res) => {
      let text = ""
      res.setEncoding("utf8").on("data", (d) => (text += d)).on("end", () => resolve({ status: res.statusCode, text, cookies: res.headers["set-cookie"] ?? [] })).on("error", reject)
    })
    req.on("timeout", () => req.destroy(new Error("No answer"))).on("error", reject).end(body)
  })
}
async function call(who, method, path, body) {
  const res = await send(method, path, {
    "X-CSRF": "1", ...(who.cookie ? { Cookie: who.cookie } : {}), ...(who.bearer ? { Authorization: `Bearer ${who.bearer}` } : {}),
    ...(body === undefined ? {} : { "Content-Type": "application/json" }) }, body === undefined ? undefined : JSON.stringify(body))
  const cookies = res.cookies.map((c) => c.split(";")[0]).filter((c) => !c.endsWith("="))
  if (cookies.length) who.cookie = cookies.join("; ")
  if (res.status >= 300) throw new Error(`${who.id ?? "device"}: ${method} ${path.split("?")[0]} ${res.status} ${res.text.slice(0, 300)}`)
  return res.text ? JSON.parse(res.text) : null
}

const now = () => Math.floor(Date.now() / 30_000)
function codeAt(key, step) {
  const bits = [...key].map((c) => "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".indexOf(c).toString(2).padStart(5, "0")).join("")
  const count = Buffer.alloc(8)
  count.writeBigUInt64BE(BigInt(step))
  const mac = createHmac("sha1", Buffer.from(bits.match(/.{8}/g).map((b) => parseInt(b, 2)))).update(count).digest()
  return String((mac.readUInt32BE(mac[19] & 15) & 0x7fffffff) % 1_000_000).padStart(6, "0")
}
/** Each code works once. */
async function code(who) {
  while (now() <= (who.step ?? 0)) await sleep(250)
  who.step = now()
  return codeAt(who.key, who.step)
}
const save = (list) => writeFileSync(state, JSON.stringify(list.map(({ id, userId, key, step }) => ({ id, userId, key, step }))), { mode: 0o600 })
const load = () => {
  if (!existsSync(state)) throw new Error("There are no people yet. First: start")
  return JSON.parse(readFileSync(state, "utf8"))
}

async function arrive(id, userId, token) {
  const who = { id, userId }
  await call(who, "POST", "/bff/invitation", { userId, token, password })
  who.key = (await call(who, "GET", "/bff/mfa/setup")).sharedKey.replace(/\s/g, "").toUpperCase()
  await call(who, "POST", "/bff/mfa/enable", { code: await code(who) })
  return who
}

async function makeFirm() {
  const [userId, token] = (process.env.INVITATION ?? "").split(".")
  if (!token) throw new Error("No invitation for the first admin.")
  const eva = await arrive("eva", userId, decodeURIComponent(token))
  const all = [eva]
  for (const p of people.slice(1)) {
    const { id } = await call(eva, "POST", "/api/users", { email: mail(p.id), displayName: p.name, roles: p.roles })
    all.push(await arrive(p.id, id, (await call(eva, "POST", `/api/users/${id}/invitation`)).token))
  }
  const idOf = (name) => all.find((x) => x.id === name).userId
  await call(eva, "POST", "/api/teams", { name: team.name, members: [{ userId: idOf(team.lead), isLead: true }, ...team.members.map((m) => ({ userId: idOf(m), isLead: false }))] })

  const service = {}
  for (const [key, s] of Object.entries(services)) service[key] = (await call(eva, "POST", "/api/service-types", { chargeBasis: "Hourly", ...s })).id
  const year = new Date().getFullYear()
  for (const c of clients) {
    const client = await call(eva, "POST", "/api/clients", {
      clientNumber: c.number, name: c.name, kvkNumber: c.kvk, emailDomains: c.domain ? [c.domain] : [], folderPatterns: [`${c.number} `.trim()],
      contacts: [{ name: c.contact, email: c.domain ? `info@${c.domain}` : null }] })
    for (const [i, s] of c.work.entries())
      await call(eva, "POST", "/api/dossiers", {
        clientId: client.id, serviceTypeId: service[s], taxYear: yearOf(s, year), deadline: `${year + (s === "btw" ? 1 : 0)}-${s === "btw" ? "01" : i ? "11" : "12"}-${s === "btw" ? "31" : "15"}`,
        chargeBasis: services[s].chargeBasis, status: i === 0 ? "InProgress" : "WaitingForDocuments" })
  }
  save(all)
  console.log(`  ${all.length} people, ${clients.length} clients`)
}

// ----- the week -----

const zone = (options) => new Intl.DateTimeFormat("sv-SE", { timeZone: "Europe/Amsterdam", ...options })
const dateOf = (ms) => zone({ dateStyle: "short" }).format(ms)
/** A time on the clock in the Netherlands, on that day. */
function at(day, time) {
  const utc = Date.parse(`${day}T${time}:00Z`)
  const shown = Date.parse(zone({ dateStyle: "short", timeStyle: "medium" }).format(utc).replace(" ", "T") + "Z")
  return utc - (shown - utc)
}
const holidays = ["01-01", "04-27", "12-25", "12-26"]
/** The last working days before today, oldest first. */
function workdays(count) {
  const days = []
  for (let noon = Date.parse(`${dateOf(Date.now())}T12:00:00Z`) - 86_400_000; days.length < count; noon -= 86_400_000)
  {
    const day = new Date(noon).toISOString().slice(0, 10)
    if (![0, 6].includes(new Date(noon).getUTCDay()) && !holidays.includes(day.slice(5))) days.unshift(day)
  }
  return days
}

/** The plan of a day as the tray app and the extension would send it: per window, 25 minutes at most. */
function blocks(plan, day, start, yearInDossier) {
  const out = []
  let t = at(day, start)
  for (const [minutes, what, service] of plan) {
    const windows = what === "-" ? [] : service ? documents(what, service, yearInDossier(what, service)) : [extra[what]]
    let left = minutes * 60_000
    for (let i = 0; left > 0 && windows.length; i++) {
      const part = Math.min(left, 25 * 60_000), w = windows[i % windows.length]
      const [startedAt, endedAt] = [t, t + part - 1000].map((ms) => new Date(ms).toISOString()) // a second to switch
      out.push({ ...w, startedAt, endedAt, contentHash: createHash("sha256").update(startedAt + w.title).digest("hex") })
      t += part
      left -= part
    }
    t += left
  }
  return out
}

async function device(who, kind) {
  const { code: pairing } = await call(who, "POST", "/api/devices/enrolment-codes")
  const d = await call({}, "POST", "/api/devices/enrol", { code: pairing, name: kind === "Desktop" ? "Kantoorlaptop" : "Chrome op kantoorlaptop", kind, platform: "Windows" })
  const res = await send("POST", "/connect/token", { "Content-Type": "application/x-www-form-urlencoded" }, new URLSearchParams({
    grant_type: "urn:midiora:params:oauth:grant-type:device_credential", client_id: kind === "Desktop" ? "maentl-desktop" : "maentl-extension",
    tenant_id: d.tenantId, device_id: d.deviceId, device_secret: d.deviceSecret }).toString())
  if (res.status !== 200) throw new Error(`No token for ${who.id}'s device: ${res.status} ${res.text.slice(0, 200)}`)
  return { bearer: JSON.parse(res.text).access_token }
}

async function playWeek() {
  const all = load()
  const by = Object.fromEntries(all.map((x) => [x.id, x]))
  await Promise.all(all.map(async (who) => {
    await call(who, "POST", "/bff/login", { email: mail(who.id), password })
    await call(who, "POST", "/bff/login/mfa", { code: await code(who) })
  }))
  const service = Object.fromEntries((await call(by.eva, "GET", "/api/service-types")).map((s) => [s.name, s.id]))
  const dossiers = Object.fromEntries((await call(by.eva, "GET", "/api/dossiers")).map((d) => [d.id, d]))
  const keyOf = Object.fromEntries(Object.entries(services).map(([k, s]) => [service[s.name], k]))
  const yearInDossier = (number, s) => Object.values(dossiers).find((d) => d.clientNumber === number && d.serviceTypeId === service[services[s].name]).taxYear

  const days = workdays(6), last = days.at(-1)
  let booked = 0
  const live = (id, i) => (days[i] !== last ? dayOf(id, i) : id === "lisa" ? openDay : id === "tom" ? dayOf(id, i) : null)
  await Promise.all(Object.keys(starts).map(async (id) => {
    const who = by[id], tray = await device(who, "Desktop"), browser = await device(who, "BrowserExtension")
    for (const [i, day] of days.entries()) {
      const plan = live(id, i)
      if (!plan) continue
      const activities = blocks(plan, day, starts[id], yearInDossier)
      for (const [from, source] of [[tray, "Desktop"], [browser, "Browser"]]) {
        const own = activities.filter((a) => a.source === source)
        if (own.length && (await call(from, "POST", "/api/ingest/activities", { activities: own })).accepted !== own.length) throw new Error(`${id}: not all activity of ${day} was accepted`)
      }
      await call(who, "POST", `/api/suggestions/build?day=${day}`)
      if (day === last) continue // this one stays open
      for (const [n, s] of (await call(who, "GET", `/api/suggestions?day=${day}&status=Open`)).entries()) {
        const category = s.activities.map((a) => internal[a.title]).find(Boolean)
        if (s.dossierId) {
          const lines = texts[keyOf[s.serviceTypeId]]
          await call(who, "POST", `/api/suggestions/${s.id}/accept`, { dossierId: s.dossierId, confirm: true, description: lines[(n + i) % lines.length] })
        } else if (category) await call(who, "POST", `/api/suggestions/${s.id}/accept`, { serviceTypeId: service[services[category].name], isBillable: false, confirm: true })
        else { await call(who, "POST", `/api/suggestions/${s.id}/reject`); continue }
        booked++
      }
    }
  }))

  // Mark approves his team, Eva approves Mark; the last two booked days still wait. One entry goes back.
  const range = `from=${days[0]}&to=${days[2]}`
  let approved = 0, back = 0
  for (const boss of [by.mark, by.eva]) {
    const waiting = (await call(boss, "GET", `/api/time-entries/firm?${range}`)).filter((e) => e.canApprove && e.status === "Confirmed")
    const wrong = back ? null : waiting.filter((e) => e.userId === by[returned.who].userId && dossiers[e.dossierId]?.clientNumber === returned.client).at(-1)
    if (wrong) { await call(boss, "POST", "/api/time-entries/return", { ids: [wrong.id], note: returned.note }); back++ }
    const ids = waiting.filter((e) => e !== wrong).map((e) => e.id)
    if (ids.length) await call(boss, "POST", "/api/time-entries/approve", { ids })
    approved += ids.length
  }
  const open = await call(by.lisa, "GET", `/api/suggestions?day=${last}&status=Open`)
  const todo = await call(by.tom, "GET", "/api/time-entries/returned")
  if (!approved || !back || todo.length !== 1 || open.length < 8) throw new Error(`The week is not complete: ${approved} approved, ${todo.length} returned to Tom, ${open.length} open for Lisa`)
  for (const who of all) await call(who, "POST", "/bff/logout")
  save(all)
  console.log(`  ${days[0]} to ${last}: ${booked} entries booked, ${approved} approved, ${back} sent back, ${open.length} suggestions waiting for Lisa on ${last}`)
}

async function showCodes() {
  const all = load()
  // Not one that was used already, and enough time to type it.
  while (now() <= Math.max(...all.map((x) => x.step ?? 0)) || 30 - ((Date.now() / 1000) % 30) < 12) await sleep(250)
  console.log(`\n${origin.origin}\nPassword for everyone: ${password}\n`)
  for (const p of people) {
    const { key } = all.find((x) => x.id === p.id)
    console.log(`  ${codeAt(key, now())}   ${mail(p.id).padEnd(26)} ${p.show}`)
  }
  console.log(`\nThese codes work for ${Math.floor(30 - ((Date.now() / 1000) % 30))} more seconds; ask again for new ones.`)
  console.log("Or put the key in an authenticator app once (it stays the same after a reset):")
  for (const p of people) console.log(`  ${p.id.padEnd(6)} ${all.find((x) => x.id === p.id).key}`)
}

async function wait() {
  for (let i = 0; ; i++) {
    if ((await send("GET", "/bff/user", {}).then((r) => r.status, () => 0)) === 401) return
    if (i > 480) throw new Error("Midiora does not start.")
    await sleep(250)
  }
}

try {
  if (phase !== "codes") await wait()
  if (phase === "firm") await makeFirm()
  else if (phase === "week") await playWeek()
  else if (phase === "codes") await showCodes()
  else if (phase !== "wait") throw new Error("firm, week, codes or wait")
} catch (error) {
  console.error(error.message)
  process.exit(1)
}

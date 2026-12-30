// Stands between the scanner and Midiora (scripts/scan.ps1). It fills Midiora with some work, writes the scan plan, stays
// signed in (a sensitive action wants a new code every five minutes), and counts the answers: a scan that only
// ever hears "sign in first" or "no such client" has looked at nothing.
import { createHmac } from "node:crypto"
import { readFileSync, renameSync, writeFileSync } from "node:fs"
import http from "node:http"

const as = process.env.SCAN_AS, password = process.env.SCAN_PASSWORD
const PEOPLE = { admin: "petra@firm-a.example", consultant: "alice@firm-a.example", device: "alice@firm-a.example" }
const api = "http://localhost:8080", agent = new http.Agent({ keepAlive: true, maxSockets: 64 })
const sleep = (ms) => new Promise((done) => setTimeout(done, ms))
let headers = { "X-CSRF": "1" }

async function call(method, path, body) {
  const res = await fetch(api + path, { method, headers: { ...headers, ...(body === undefined ? {} : { "Content-Type": "application/json" }) }, body: body === undefined ? undefined : JSON.stringify(body) })
  const cookie = res.headers.getSetCookie().map((c) => c.split(";")[0]).filter((c) => !c.endsWith("="))
  if (cookie.length) headers = { ...headers, Cookie: cookie.join("; ") }
  const text = await res.text()
  if (!res.ok) console.log(`setup: ${method} ${path} ${res.status} ${text.slice(0, 200)}`)
  try { return JSON.parse(text) } catch { return null }
}

let key = "", lastStep = 0
async function code() {
  let step
  while ((step = Math.floor(Date.now() / 30_000)) === lastStep) await sleep(500) // each code works once
  lastStep = step
  const bits = [...key].map((c) => "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".indexOf(c).toString(2).padStart(5, "0")).join("")
  const count = Buffer.alloc(8)
  count.writeBigUInt64BE(BigInt(step))
  const mac = createHmac("sha1", Buffer.from(bits.match(/.{8}/g).map((b) => parseInt(b, 2)))).update(count).digest()
  return String((mac.readUInt32BE(mac[19] & 15) & 0x7fffffff) % 1_000_000).padStart(6, "0")
}

const day = (back = 0) => new Date(Date.now() - back * 86_400_000).toISOString().slice(0, 10)
const at = (minutes) => new Date(Date.now() - minutes * 60_000).toISOString()
const activity = (n, source = "Desktop") => ({ source, startedAt: at(30 * n + 25), endedAt: at(30 * n), app: "EXCEL.EXE", title: `Jansen IB ${2020 + n}.xlsx`, reference: "\\\\Klanten\\1001", signals: ["client:1001"] })

/** Valid values for the scanner to start from, by operation: what it changes one at a time only gets past the front door when the rest is right. */
async function prepare() {
  const none = "11111111-1111-4111-8111-111111111111"
  const ids = { any: none }, bodies = {}
  if (as !== "anonymous") {
    await call("POST", "/bff/login", { email: PEOPLE[as], password })
    key = (await call("GET", "/bff/mfa/setup")).sharedKey
    await call("POST", "/bff/mfa/enable", { code: await code() })
    const pairing = await call("POST", "/api/devices/enrolment-codes")
    const session = headers
    headers = { "X-CSRF": "1" } // a device has no session
    const device = await call("POST", "/api/devices/enrol", { code: pairing.code, name: "Scan", kind: "Desktop" })
    const token = async () => (await (await fetch(`${api}/connect/token`, { method: "POST", body: new URLSearchParams({
      grant_type: DEVICE_GRANT, client_id: "maentl-desktop", tenant_id: device.tenantId, device_id: device.deviceId, device_secret: device.deviceSecret }) })).json()).access_token
    headers = { Authorization: `Bearer ${await token()}` }
    await call("POST", "/api/ingest/activities", { activities: [1, 2, 3, 4].map((n) => activity(n)) })
    if (as === "device") {
      setInterval(async () => { headers = { Authorization: `Bearer ${await token()}` } }, 300_000)
    } else {
      headers = session
      setInterval(async () => { await call("POST", "/bff/step-up", { code: await code() }) }, 120_000)
      const [clients, services, people] = [await call("GET", "/api/clients"), await call("GET", "/api/service-types"), as === "admin" ? await call("GET", "/api/users") : []]
      ids.client = clients[0].id
      ids.service = services.find((s) => !s.isInternal).id
      const dossier = { clientId: ids.client, serviceTypeId: ids.service, taxYear: 2024, chargeBasis: "Hourly", status: "InProgress", notes: "scan" }
      ids.dossier = (await call("GET", "/api/dossiers"))?.[0]?.id ?? (await call("POST", "/api/dossiers", dossier))?.id
      const entry = { dossierId: ids.dossier, serviceTypeId: ids.service, workDate: day(), actualMinutes: 30, chargeBasis: "Hourly", isBillable: true, description: "scan" }
      const made = []
      for (let n = 0; n < 4; n++) made.push((await call("POST", "/api/time-entries", entry))?.id ?? none)
      ;[ids.entry, ids.entryToDelete, ids.entryToConfirm, ids.entryToApprove] = made
      await call("POST", `/api/suggestions/build?day=${day()}`)
      ids.suggestion = (await call("GET", `/api/suggestions?day=${day()}`))?.[0]?.id
      ids.activity = (await call("GET", `/api/activities?from=${at(1440)}&to=${at(0)}`))?.[0]?.id
      ids.device = (await call("GET", "/api/devices"))?.[0]?.id
      const [sam, bob] = ["sam@", "bob@"].map((who) => people?.find((p) => p.email.startsWith(who))?.id ?? none)
      ids.user = sam
      const team = { name: "Scan", members: [{ userId: bob, isLead: true }] }
      if (as === "admin") ids.team = (await call("POST", "/api/teams", team))?.id
      Object.assign(bodies, {
        TimeEntryRequest: entry, DossierRequest: dossier, TeamRequest: { ...team, name: "Scan 2" }, ApproveTimeRequest: { ids: [made[3]] }, ReturnTimeRequest: { ids: [made[3]], note: "scan" },
        AcceptSuggestionRequest: { ...entry, workDate: undefined, confirm: false },
      })
    }
  }
  return { ids, bodies }
}
const DEVICE_GRANT = "urn:midiora:params:oauth:grant-type:device_credential"

const BODIES = {
  LoginRequest: { email: "alice@firm-a.example", password: "not the password" }, CodeRequest: { code: "123456" }, InvitationRequest: { userId: "11111111-1111-4111-8111-111111111111", token: "abc", password: "a long password 1" },
  PasskeyRequest: { credential: { id: "abc", type: "public-key" } }, NewPasskeyRequest: { name: "Key", credential: { id: "abc", type: "public-key" } }, DeviceEnrolRequest: { code: "ABCD-EFGH", name: "Scan", kind: "Desktop", platform: "Windows" },
  ActivityBatchRequest: { activities: [activity(9)] }, ClientRequest: { clientNumber: "9001", name: "Scan BV", kvkNumber: "12345678", vatNumber: null, emailDomains: ["scan.nl"], folderPatterns: ["Scan"], contacts: [{ name: "Jan", email: "jan@scan.nl", phone: "0201234567" }], isActive: true },
  FirmMicrosoft365Request: { directoryId: "11111111-1111-4111-8111-111111111111" }, Microsoft365CompleteRequest: { code: "abc", state: "abc" }, FirmSettingsRequest: { activityRetentionDays: 90, browserDomains: ["kvk.nl"], excludedApps: ["signal"], partnerSelfApproval: true, pilotReport: true },
  UserRequest: { email: "new@firm-a.example", displayName: "New", roles: ["Consultant"] }, ServiceTypeRequest: { name: "Scan", standardMinutes: 60, chargeBasis: "Standard", hourlyRate: 100, fixedFee: 200, feeOncePerDossier: false, isInternal: false, isActive: true },
  ServiceTypeUpdateRequest: { name: "Scan", chargeBasis: "Standard", feeOncePerDossier: false, isActive: true }, ServicePriceRequest: { standardMinutes: 60, hourlyRate: 100, fixedFee: 200 }, DossierStatusRequest: { status: "InProgress" }, CapturePauseRequest: { minutes: 30 },
  SplitSuggestionRequest: { minutes: 10 }, TimeExportRequest: { from: day(7), to: day(), includeExported: true }, AuditFilter: { entityType: "Client", entityId: "abc", from: day(7), to: day() },
}

/** The project's own list of addresses, with a real value for each part. */
function filled({ ids, bodies }) {
  const spec = JSON.parse(readFileSync("/api.json", "utf8"))
  const idFor = (path, method) =>
    path.startsWith("/api/clients") ? ids.client : path.startsWith("/api/devices") ? ids.device : path.startsWith("/api/users") ? ids.user : path.startsWith("/api/teams") ? ids.team
    : path.startsWith("/api/service") ? ids.service : path.startsWith("/api/dossiers") ? ids.dossier : path.startsWith("/api/activities") ? ids.activity : path.startsWith("/api/suggestions") ? ids.suggestion
    : method === "delete" ? ids.entryToDelete : path.endsWith("/confirm") ? ids.entryToConfirm : path.endsWith("/approve") ? ids.entryToApprove : ids.entry
  const query = { from: day(30), From: day(30), to: day(), To: day(), day: day(), search: "Jansen", taxYear: 2025, take: 50, before: 100000, EntityType: "Client", EntityId: "abc", clientId: ids.client ?? ids.any, userId: ids.user ?? ids.any, ActorId: ids.user ?? ids.any, includeInactive: true, dryRun: true, validFrom: day() }
  for (const [path, operations] of Object.entries(spec.paths)) {
    if (as === "device" && !path.startsWith("/api/ingest")) { delete spec.paths[path]; continue }
    for (const [method, operation] of Object.entries(operations)) {
      for (const p of operation.parameters ?? []) {
        let value = p.name === "id" ? (idFor(path, method) ?? ids.any) : query[p.name]
        if (p.schema.format === "date-time") value = method === "delete" ? at(p.name === "from" ? 90_000 : 80_000) : at(p.name === "from" ? 1440 : 0)
        if (path === "/api/suggestions/build") value = day(3) // building today again would replace the suggestion used below
        if (value !== undefined) p.example = value
      }
      const content = operation.requestBody?.content
      if (content?.["application/json"]) {
        const media = content["application/json"], name = media.schema.$ref?.split("/").at(-1)
        let example = bodies[name] ?? BODIES[name]
        if (method === "put" && name === "ClientRequest") example = { ...example, clientNumber: "9002", name: "Scan 2 BV" }
        // Not the same as what the scan itself makes with POST: that would only ever be "already exists".
        if (method === "put" && name === "TeamRequest") example = { ...example, name: "Scan 3" }
        if (method === "put" && name === "DossierRequest") example = { ...example, taxYear: 2022 }
        if (example) media.example = JSON.stringify(example) // as text: ZAP writes an object as {a=1}
        else if (as !== "anonymous") console.log(`setup: no example for ${name}`)
        operation.requestBody.content = { "application/json": media }
      }
    }
  }
  return spec
}

const target = "http://localhost:9000"
const plan = (spec) => `env:
  contexts:
    - name: midiora
      urls: ["${target}"]
      excludePaths: ["${target}/bff/logout.*"${as === "admin" || as === "consultant" ? `, "${target}/bff/login.*"` : ""}${as === "admin" ? `, "${target}/bff/step-up.*"` : ""}]
      # (wrong codes would lock this admin out of the sensitive actions; the consultant's scan does look at step-up)
  parameters: { failOnError: true, progressToStdout: true }
jobs:
  - type: passiveScan-config
    parameters: { maxAlertsPerRule: 0 }
  - type: alertFilter # The scanner gives something its own id as a name, gets it back, and takes that for a file it was not to see.
    alertFilters:
      - { ruleId: 6, newRisk: "False Positive", context: midiora, attack: "[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}", attackRegex: true }
  - type: openapi
    parameters: { apiFile: /zap/wrk/${spec}, targetUrl: "${target}", context: midiora }
  - type: spider
    parameters: { context: midiora, url: "${target}/", maxDuration: 1 }
  - type: passiveScan-wait
    parameters: { maxDuration: 3 }
  - type: activeScan-config
    parameters: { threadPerHost: 16, maxAlertsPerRule: 50 }
  - type: activeScan
    parameters: { context: midiora }
  - type: passiveScan-wait
    parameters: { maxDuration: 3 }
  - type: report
    parameters: { template: traditional-json-plus, reportDir: /zap/wrk, reportFile: report.json }
  - type: report
    parameters: { template: traditional-html, reportDir: /zap/wrk, reportFile: report.html }
`

/** A little website with three known holes. A scanner that finds nothing here would find nothing anywhere. */
function leakySite() {
  const passwd = "root:x:0:0:root:/root:/bin/bash\ndaemon:x:1:1:daemon:/usr/sbin:/usr/sbin/nologin\n"
  http.createServer((req, res) => {
    const q = new URL(req.url, api), v = (name) => q.searchParams.get(name) ?? ""
    const html = (text) => res.writeHead(200, { "Content-Type": "text/html" }).end(`<html><body>${text}</body></html>`)
    if (q.pathname === "/echo") return html(v("text"))
    if (q.pathname === "/client") return v("id").includes("'") ? res.writeHead(500, { "Content-Type": "text/html" }).end("ERROR: unterminated quoted string at or near \"'\" org.postgresql.util.PSQLException") : html("client")
    if (q.pathname === "/file") return html(/etc\/passwd/.test(v("name")) ? passwd : "file")
    html("home")
  }).listen(8081)
  const get = (name, example) => ({ get: { parameters: [{ name, in: "query", schema: { type: "string" }, example }], responses: { 200: { description: "ok" } } } })
  return { openapi: "3.0.1", info: { title: "leaky", version: "1" }, paths: { "/echo": get("text", "hello"), "/client": get("id", "1"), "/file": get("name", "a.txt") } }
}

// ---------- start ----------

let spec
if (as === "control") spec = leakySite()
else {
  for (let i = 0; ; i++)
    try { await fetch(`${api}/bff/user`); break } catch (e) { if (i > 80) throw e; await sleep(1000) }
  spec = filled(await prepare())
}
const patterns = Object.entries(spec.paths).flatMap(([path, operations]) =>
  Object.keys(operations).map((method) => ({ name: `${method.toUpperCase()} ${path}`, method: method.toUpperCase(), is: new RegExp(`^${path.replace(/\{\w+\}/g, "[^/]+")}/?$`), parts: path.split("{").length })))
  .sort((a, b) => a.parts - b.parts)

const counts = {}, first = {}, failures = []
http.createServer((req, res) => {
  const parts = []
  req.on("data", (d) => parts.push(d)).on("end", () => {
    const body = Buffer.concat(parts)
    const from = Date.now()
    const mine = Object.fromEntries(Object.entries(req.headers).filter(([k]) => !["host", "cookie", "x-csrf", "authorization", "connection", "content-length", "transfer-encoding", "proxy-connection"].includes(k)))
    const out = http.request({ host: "localhost", port: as === "control" ? 8081 : 8080, agent, method: req.method, path: req.url, headers: { ...mine, ...headers, Host: "localhost:8080", ...(body.length || req.method !== "GET" ? { "Content-Length": body.length } : {}) } }, (answer) => {
      const back = []
      answer.on("data", (d) => back.push(d)).on("end", () => {
        const name = patterns.find((p) => p.method === req.method && p.is.test(req.url.split("?")[0]))?.name ?? "other"
        const row = (counts[name] ??= {})
        row[answer.statusCode] = (row[answer.statusCode] ?? 0) + 1
        const ms = Date.now() - from
        first[name] ??= { status: answer.statusCode, url: req.url, body: body.toString("utf8").slice(0, 500), answer: Buffer.concat(back).toString("utf8").slice(0, 200) }
        if ((answer.statusCode >= 500 || ms > 5_000) && failures.length < 500) failures.push({ name, status: answer.statusCode, ms, url: req.url, body: body.toString("utf8").slice(0, 2000), answer: Buffer.concat(back).toString("utf8").slice(0, 500) })
        const pass = { ...answer.headers }
        delete pass["transfer-encoding"]; delete pass.connection; delete pass["content-length"]
        // The random number of an error can hold 13 digits that pass for a credit card.
        const text = Buffer.concat(back)
        const given = String(pass["content-type"]).includes("problem+json") ? Buffer.from(text.toString("utf8").replace(/"traceId":"[^"]*"/, '"traceId":"-"')) : text
        res.writeHead(answer.statusCode, pass).end(given)
      })
    })
    out.on("error", (e) => { (counts.broken ??= {})[e.code ?? "error"] = ((counts.broken ?? {})[e.code ?? "error"] ?? 0) + 1; if (!res.headersSent) res.writeHead(502).end(); else res.destroy() })
    out.end(body)
  })
}).listen(9000, () => {
  writeFileSync("/out/api.json", JSON.stringify(spec, null, 1))
  writeFileSync("/out/plan.tmp", plan("api.json"))
  renameSync("/out/plan.tmp", "/out/plan.yaml") // the sign that it can start
  console.log("ready")
})
setInterval(() => {
  writeFileSync("/out/answers.tmp", JSON.stringify({ counts, failures, first }, null, 1))
  renameSync("/out/answers.tmp", "/out/answers.json") // never half a file
}, 2000)

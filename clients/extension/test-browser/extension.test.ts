import assert from "node:assert/strict"
import { execFileSync } from "node:child_process"
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs"
import { createServer, type IncomingMessage, type ServerResponse } from "node:http"
import type { AddressInfo } from "node:net"
import { tmpdir } from "node:os"
import path from "node:path"
import { after, before, test } from "node:test"
import type { Reply } from "../src/browser.ts"
import { Chromium, installed, sleep, until, type Driver, type Kind } from "./chromium.ts"
import { Firefox, firefox } from "./firefox.ts"

// The extension as it is built, in the real Chrome, Edge and Firefox, with a made-up Midiora and made-up websites on this
// computer. Round 5 of the vulnerability plan. Run with: npm run test:browser
// (one browser: set ONLY to chrome, edge or firefox)

const DEVICE = "7d1f4e0a-0000-4000-8000-000000000001"
const built = mkdtempSync(path.join(tmpdir(), "midiora-extension-"))

before(() => {
  execFileSync(process.execPath, [path.join(import.meta.dirname, "..", "scripts", "build.mjs"), built], { stdio: "ignore" })
  // The one difference with the real thing: the question "may it reach this address" is answered beforehand, as nobody can click it.
  for (const file of ["chrome", "firefox"].map((folder) => path.join(built, folder, "manifest.json")))
    writeFileSync(file, JSON.stringify({ ...JSON.parse(readFileSync(file, "utf8")), host_permissions: ["http://localhost/*"] }))
})
after(() => rmSync(built, { recursive: true, force: true }))

interface Sent { title: string | null; reference: string | null }

/** Midiora on localhost, websites on *.midiora.test. */
class World {
  sent: Sent[] = []
  hosts: string[] = []
  /** Someone else answers instead of Midiora. */
  instead: ((path: string, res: ServerResponse) => boolean) | null = null
  session: Record<string, unknown> = {}
  port = 0
  private readonly server = createServer((req, res) => void this.answer(req, res).catch(() => res.destroy()))

  async start(): Promise<void> {
    await new Promise<void>((done) => this.server.listen(0, "127.0.0.1", done))
    this.port = (this.server.address() as AddressInfo).port
  }
  stop(): void {
    this.server.closeAllConnections()
    this.server.close()
  }
  get midiora(): string { return `http://localhost:${this.port}` }
  site(host: string, address = ""): string { return `http://${host}.midiora.test:${this.port}/${address}` }

  private async answer(req: IncomingMessage, res: ServerResponse): Promise<void> {
    let body = ""
    for await (const part of req) body += part
    const url = new URL(req.url!, "http://x")
    const host = (req.headers.host ?? "").split(":")[0]
    this.hosts.push(`${host}${url.pathname}`)
    if (host !== "localhost") return this.page(url, res)
    if (this.instead?.(url.pathname, res)) return
    const json = (value: unknown) => res.writeHead(200, { "Content-Type": "application/json" }).end(JSON.stringify(value))
    switch (url.pathname) {
      case "/api/devices/enrol": return void json({ tenantId: DEVICE, deviceId: DEVICE, deviceSecret: "device-secret", userEmail: "alice@a.test" })
      case "/connect/token": return void json({ access_token: "token", expires_in: 900 })
      case "/api/ingest/session":
        return void json({ deviceId: DEVICE, deviceName: "x", userEmail: "alice@a.test", userName: null, browserDomains: ["firm.midiora.test"], paused: false, pausedUntil: null, ...this.session })
      case "/api/ingest/activities": {
        const { activities } = JSON.parse(body) as { activities: Sent[] }
        this.sent.push(...activities)
        return void json({ accepted: activities.length, duplicates: 0 })
      }
    }
    res.writeHead(404).end()
  }

  private async page(url: URL, res: ServerResponse): Promise<void> {
    if (url.searchParams.has("slow")) await sleep(1_500)
    res.writeHead(200, { "Content-Type": "text/html" })
    const title = url.searchParams.get("title")
    res.write(`<!doctype html>${title === null ? "" : `<title>${title.replaceAll("<", "&lt;")}</title>`}<p>page`)
    // The rest of the page comes late, title included: what does the browser say in the meantime?
    if (url.searchParams.has("late")) { await sleep(4_500); res.write("<title>Late title</title>") }
    res.end()
  }
}

/** The extension in one browser, paired. */
class Setup {
  readonly world = new World()
  browser!: Driver
  id = ""
  popup = ""
  page = ""

  async start(kind: Kind | "firefox"): Promise<void> {
    await this.world.start()
    this.browser = kind === "firefox" ? await Firefox.start(["firm", "private", "evil"].map((h) => `${h}.midiora.test`)) : Chromium.start(kind)
    this.id = await this.browser.install(path.join(built, kind === "firefox" ? "firefox" : "chrome"))
    this.page = await this.browser.open("about:blank")
    this.popup = await this.browser.open(`${this.id}popup.html`, true)
    await until("the popup", () => this.browser.run<boolean>(this.popup, "!!document.querySelector('#server')").catch(() => false))
    // Whether someone uses this computer says nothing here.
    if (this.browser instanceof Chromium) {
      const { targetId } = await until("the background", async () => (await (this.browser as Chromium).targets()).find((t) => t.type === "service_worker" && t.url.startsWith(this.id)))
      await until("its start", () => this.browser.run<boolean>(targetId, "typeof chrome !== 'undefined' && !!chrome.idle"))
      await this.browser.run(targetId, "void (chrome.idle.queryState = async () => 'active')")
    } else await this.browser.run(await this.browser.open(`${this.id}popup.html`, true), // a page of its own: what a page made is gone when it reloads
      "chrome.runtime.getBackgroundPage().then((w) => { w.browser.idle.queryState = async () => 'active' })")
  }
  async stop(): Promise<void> {
    await this.browser?.close()
    this.world.stop()
  }
  say(message: object): Promise<Reply> { return this.browser.run<Reply>(this.popup, `chrome.runtime.sendMessage(${JSON.stringify(message)})`) }
  stored(): Promise<Record<string, any>> { return this.browser.run(this.popup, "chrome.storage.local.get(null)") }

  /** As a person does: type the address and the code, and click. Firefox wants a real click there, which no test can give: it gets the message behind the click. */
  async pair(): Promise<void> {
    if (this.browser instanceof Firefox) await this.say({ type: "pair", server: this.world.midiora, code: "ABCD-EFGH" })
    else await this.browser.run(this.popup, `(() => { document.querySelector('#server').value = '${this.world.midiora}'; document.querySelector('#code').value = 'ABCD-EFGH'; document.querySelector('button').click() })()`)
    await until("being paired", async () => (await this.stored()).credential)
  }
  async visit(url: string, ms = 3_600): Promise<void> {
    await this.browser.front(this.page)
    await this.browser.navigate(this.page, url)
    await sleep(ms)
  }
  /** Ends the block that runs, sends everything, and gives what Midiora got since the last time. */
  async collect(): Promise<Sent[]> {
    await this.visit("about:blank", 300)
    await this.say({ type: "sync" })
    return this.world.sent.splice(0)
  }
}

// Side by side: most of the time is waiting for blocks of three seconds.
test("in a real browser", { concurrency: true }, async (all) => void (await Promise.all((["chrome", "edge", "firefox"] as const).filter((k) => !process.env.ONLY || process.env.ONLY === k).map((kind) =>
  all.test(kind, { skip: (kind === "firefox" ? firefox() : installed(kind)) ? false : "not installed", concurrency: false, timeout: 180_000 }, async (t) => {
    const s = new Setup()
    const { world } = s
    try {
      await s.start(kind)
      await s.pair()

      // Each attack starts paired and with Midiora itself, whatever the one before did.
      t.beforeEach(async () => {
        world.instead = null
        world.session = {}
        if (!(await s.stored()).credential) {
          await s.browser.run(s.popup, "void location.reload()").catch(() => undefined)
          await until("the pairing form", () => s.browser.run<boolean>(s.popup, "!!document.querySelector('#server')").catch(() => false))
          await s.pair()
        }
      })

      await t.test("records a business site, and nothing about any other", async () => {
        await s.visit(world.site("firm", "dossier?id=1&title=Jansen%20BV"))
        await s.visit(world.site("private", "ziekte?title=Geheime%20diagnose"))
        const sent = await s.collect()
        assert.deepEqual(sent.map((a) => a.title), ["Jansen BV", "Other browsing"])
        assert.equal(sent[0].reference, world.site("firm", "dossier"))
        assert.ok(!JSON.stringify(sent).includes("private") && !JSON.stringify(sent).includes("eheim"))
      })

      await t.test("a page without a title does not give away its query string", async () => {
        await s.visit(world.site("firm", "reset?token=geheim#geheim"))
        const sent = await s.collect()
        assert.equal(sent.length, 1)
        assert.ok(!JSON.stringify(sent).includes("geheim"), JSON.stringify(sent))
      })

      await t.test("the title of a private site is not put on the business site that loads after it", async () => {
        await s.visit(world.site("private", "x?title=Geheime%20diagnose"), 1_000)
        await s.visit(world.site("firm", "traag?slow=1&late=1"), 9_500)
        const sent = await s.collect()
        assert.ok(sent.some((a) => a.title === "Late title"), JSON.stringify(sent))
        assert.ok(!JSON.stringify(sent).includes("Geheime"), JSON.stringify(sent))
      })

      await t.test("a private window is not recorded", { skip: s.browser instanceof Chromium ? false : "Firefox cannot open one for a test; the same line in the manifest forbids it" }, async () => {
        const browser = s.browser as Chromium
        const { browserContextId } = await browser.send("Target.createBrowserContext")
        const { targetId } = await browser.send("Target.createTarget", { url: world.site("firm", "incognito?title=Prive%20venster"), browserContextId })
        await browser.send("Target.activateTarget", { targetId })
        await sleep(4_000)
        await browser.send("Target.disposeBrowserContext", { browserContextId })
        assert.ok(!JSON.stringify(await s.collect()).includes("incognito"))
      })

      await t.test("a website cannot reach the extension", async () => {
        await s.visit(world.site("firm", "aanval?title=Aanval"), 1_000)
        const reached = await s.browser.run<Record<string, unknown>>(s.page, `(async () => {
          const extension = '${s.id}'
          const loads = (tag, file) => new Promise((done) => {
            const e = document.createElement(tag)
            e.onload = () => done(true); e.onerror = () => done(false); setTimeout(() => done('nothing'), 1500)
            e.src = extension + file; document.body.append(e)
          })
          const frame = document.createElement('iframe')
          frame.src = extension + 'popup.html'
          document.body.append(frame)
          await new Promise((done) => setTimeout(done, 1000))
          let inside = false
          try { inside = !!frame.contentDocument?.querySelector('#app') } catch { inside = false }
          return {
            runtime: typeof chrome !== 'undefined' && !!chrome.runtime?.sendMessage,
            script: await loads('script', 'background.js'),
            read: await fetch(extension + 'manifest.json').then(() => true, () => false),
            inside,
          }
        })()`)
        assert.deepEqual(reached, { runtime: false, script: false, read: false, inside: false })
        if (s.browser instanceof Chromium)
          assert.equal((await s.browser.targets()).filter((x) => x.url.startsWith(`${s.id}popup`)).length, 1, "the popup opened inside the page")
        assert.ok((await s.stored()).credential)
        await s.collect()
      })

      await t.test("code in a title is text in the popup", async () => {
        world.instead = (p, res) => p === "/api/ingest/activities" && !!res.writeHead(503).end() // stays in the list as waiting
        await s.visit(world.site("firm", `x?title=${encodeURIComponent(`"'><img src=x onerror="document.title='HIT'"><script>document.title='HIT'</script>`)}`))
        await s.visit("about:blank", 300)
        await s.browser.run(s.popup, "void location.reload()").catch(() => undefined)
        await until("the list", () => s.browser.run<boolean>(s.popup, "document.body.innerText.includes('onerror')").catch(() => false))
        assert.deepEqual(await s.browser.run(s.popup, "[document.title === 'HIT', document.querySelectorAll('img, #app script').length]"), [false, 0])
        world.instead = null
        assert.equal((await s.collect()).length, 1)
      })

      await t.test("a hotel network does not unpair or lose anything", async () => {
        await s.visit(world.site("firm", "wacht?title=Blijft%20wachten"))
        // Every address refuses, so it asks for a new token too.
        world.instead = (_p, res) => !!res.writeHead(403, { "Content-Type": "text/html" }).end("<html>Welcome to the hotel</html>")
        await s.collect()
        const stored = await s.stored()
        assert.ok(stored.credential, "unpaired")
        assert.ok(stored.queue.pending.some((p: Sent) => p.title === "Blijft wachten"), "lost")
        world.instead = null
        assert.ok((await s.collect()).some((a) => a.title === "Blijft wachten"))
      })

      await t.test("being sent on to another server is not followed", async () => {
        await s.visit(world.site("firm", "door?title=Niet%20doorsturen"))
        world.hosts.length = 0
        world.instead = (p, res) => !!res.writeHead(307, { Location: `${world.site("evil").slice(0, -1)}${p}`, "Access-Control-Allow-Origin": "*" }).end()
        await s.collect()
        world.instead = null
        assert.ok(!world.hosts.some((h) => h.startsWith("evil")), world.hosts.join(", "))
        assert.ok((await s.collect()).some((a) => a.title === "Niet doorsturen"))
      })

      await t.test("strange answers about the pause and the sites do not stop or start recording", async () => {
        world.session = { paused: true, pausedUntil: "soon" }
        await s.say({ type: "sync" })
        assert.equal((await s.say({ type: "status" })).status?.status, "paused")
        world.instead = (p, res) => p === "/api/ingest/session" && !!res.writeHead(200, { "Content-Type": "application/json" }).end("{}")
        await s.say({ type: "sync" })
        assert.equal((await s.say({ type: "status" })).status?.pausedInWeb, true, "the pause ended")
        world.instead = null
        world.session = { browserDomains: "firm.midiora.test" }
        await s.say({ type: "sync" })
        world.session = {}
        await s.say({ type: "sync" })
        await s.visit(world.site("firm", "weer?title=Weer%20bezig"))
        assert.ok((await s.collect()).some((a) => a.title === "Weer bezig"))
      })

      await t.test("a pause works at once, also when the server hangs", async () => {
        await s.visit(world.site("firm", "hangt?title=Hangt"))
        world.instead = () => true // never answers
        const syncing = s.say({ type: "sync" }).catch(() => null)
        await sleep(500)
        const from = Date.now()
        const reply = await s.say({ type: "pause", minutes: null })
        const took = Date.now() - from
        world.instead = null
        assert.equal(reply.status?.status, "paused")
        assert.ok(took < 3_000, `${took} ms`)
        await syncing
        await s.say({ type: "resume" })
        assert.ok((await s.collect()).some((a) => a.title === "Hangt"))
      })

      await t.test("a website that changes its title all the time does not hold up the extension", async () => {
        await s.visit(world.site("private", "druk?title=x"), 500)
        await s.browser.run(s.page, "void setInterval(() => { document.title = Math.random() }, 1)")
        await sleep(4_000)
        const from = Date.now()
        await s.say({ type: "status" })
        const took = Date.now() - from
        await s.collect()
        assert.ok(took < 2_000, `${took} ms`)
      })

      await t.test("damaged storage does not stop recording", async () => {
        const problems: string[] = []
        for (const damage of ["{queue:null}", "{queue:{pending:null,sent:null}}", "{queue:{pending:[null,5],sent:[null]}}", "{queue:'x'}", "{domains:'x'}", "{domains:[null]}", "{pausedUntil:'x'}", "{credential:5}", "{credential:{server:'file:///x'}}"]) {
          const whole = await s.stored()
          await s.browser.run(s.popup, `chrome.storage.local.set(${damage})`)
          const reply = await s.say({ type: "status" }).catch((e: unknown) => ({ ok: false, error: String(e) }) as Reply)
          if (!reply.ok) problems.push(`${damage}: ${reply.error}`)
          const synced = await s.say({ type: "sync" }).catch((e: unknown) => ({ ok: false, error: String(e) }) as Reply)
          if (!synced.ok) problems.push(`${damage}: sync ${synced.error}`)
          await s.browser.run(s.popup, `chrome.storage.local.set(${JSON.stringify({ ...whole, queue: { pending: [], sent: [] } })})`)
        }
        assert.equal(problems.length, 0, problems.join("\n"))
      })

      await t.test("the firm disconnects it: nothing stays behind", async () => {
        await s.visit(world.site("firm", "laatste?title=Laatste"))
        world.instead = (p, res) => p === "/connect/token" ? !!res.writeHead(400, { "Content-Type": "application/json" }).end('{"error":"invalid_grant"}') : p.startsWith("/api") && !!res.writeHead(403).end()
        await s.collect()
        const stored = await s.stored()
        assert.deepEqual(Object.keys(stored).filter((k) => k !== "lastError"), [])
        assert.ok(!JSON.stringify(await s.browser.run(s.popup, "chrome.storage.session.get(null)")).includes("Laatste"))
      })
    } finally {
      await s.stop()
    }
  })))))

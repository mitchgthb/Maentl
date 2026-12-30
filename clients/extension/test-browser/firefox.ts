import { spawn, type ChildProcess } from "node:child_process"
import { existsSync, mkdtempSync, rmSync, writeFileSync } from "node:fs"
import { tmpdir } from "node:os"
import path from "node:path"
import { sleep, type Driver } from "./chromium.ts"

// The same for the Firefox installed on this computer, over WebDriver BiDi, with an empty profile.

const PLACES = [process.env.FIREFOX_PATH ?? "", "C:\\Program Files\\Mozilla Firefox\\firefox.exe", "/usr/bin/firefox", "/Applications/Firefox.app/Contents/MacOS/firefox"]
export const firefox = (): string | undefined => PLACES.find((p) => p && existsSync(p))

const ID = "11111111-2222-4333-8444-555555555555" // of the extension's own pages; Firefox makes one up otherwise

export class Firefox implements Driver {
  private last = 0
  private readonly waiting = new Map<number, (message: any) => void>()
  private readonly process: ChildProcess
  private readonly socket: WebSocket
  private readonly profile: string

  private constructor(process: ChildProcess, socket: WebSocket, profile: string) {
    this.process = process
    this.socket = socket
    this.profile = profile
    socket.onmessage = (event) => {
      const message = JSON.parse(String(event.data))
      this.waiting.get(message.id)?.(message)
      this.waiting.delete(message.id)
    }
  }

  static async start(sites: string[]): Promise<Firefox> {
    const profile = mkdtempSync(path.join(tmpdir(), "midiora-firefox-"))
    const settings: Record<string, unknown> = {
      "extensions.webextensions.uuids": JSON.stringify({ "midiora-extension@maentl": ID }),
      "extensions.background.idle.timeout": 600_000,
      // Only this computer: the made-up websites are local, and everything else goes to a proxy that is not there.
      "network.dns.localDomains": sites.join(","),
      "network.proxy.type": 1, "network.proxy.http": "127.0.0.1", "network.proxy.http_port": 9, "network.proxy.ssl": "127.0.0.1", "network.proxy.ssl_port": 9,
      "network.proxy.no_proxies_on": [...sites, "localhost", "127.0.0.1"].join(","),
      "datareporting.policy.dataSubmissionEnabled": false, "app.update.enabled": false,
    }
    writeFileSync(path.join(profile, "user.js"), Object.entries(settings).map(([k, v]) => `user_pref(${JSON.stringify(k)}, ${JSON.stringify(v)});`).join("\n"))
    // System access: without it a test may not open the extension's own page. Only for this empty profile.
    const process_ = spawn(firefox()!, ["--headless", "--no-remote", "--profile", profile, "--remote-debugging-port=0"],
      { stdio: ["ignore", "ignore", "pipe"], env: { ...process.env, MOZ_REMOTE_ALLOW_SYSTEM_ACCESS: "1" } })
    const address = await new Promise<string>((done, fail) => {
      let text = ""
      process_.stderr!.on("data", (part) => {
        text += part
        const found = /ws:\/\/\S+/.exec(text)
        if (found) done(found[0])
      })
      setTimeout(() => fail(new Error("Firefox did not start.")), 30_000).unref()
    })
    const socket = new WebSocket(`${address}/session`)
    await new Promise((done, fail) => { socket.onopen = done; socket.onerror = fail })
    const browser = new Firefox(process_, socket, profile)
    await browser.send("session.new", { capabilities: {} })
    return browser
  }

  private send(method: string, params: object = {}): Promise<any> {
    const id = ++this.last
    return new Promise((resolve, reject) => {
      const late = setTimeout(() => reject(new Error(`No answer to ${method}`)), 20_000)
      this.waiting.set(id, (message) => {
        clearTimeout(late)
        if (message.type === "error") reject(new Error(`${method}: ${message.message}`))
        else resolve(message.result)
      })
      this.socket.send(JSON.stringify({ id, method, params }))
    })
  }

  async install(folder: string): Promise<string> {
    await this.send("webExtension.install", { extensionData: { type: "path", path: folder } })
    return `moz-extension://${ID}/`
  }
  async open(url: string, background = false): Promise<string> {
    const { context } = await this.send("browsingContext.create", { type: "tab", background })
    if (url !== "about:blank") await this.navigate(context, url)
    return context as string
  }
  async navigate(page: string, url: string): Promise<void> { await this.send("browsingContext.navigate", { context: page, url, wait: "none" }) }
  async front(page: string): Promise<void> { await this.send("browsingContext.activate", { context: page }) }

  async run<T>(page: string, expression: string): Promise<T> {
    // As text: BiDi has its own way of writing down objects.
    const answer = await this.send("script.evaluate", { expression: `(async () => JSON.stringify([await (${expression})]))()`, target: { context: page }, awaitPromise: true, userActivation: true })
    if (answer.type === "exception") throw new Error(answer.exceptionDetails.text)
    return (JSON.parse(answer.result.value) as T[])[0]
  }

  async close(): Promise<void> {
    const gone = new Promise((done) => this.process.once("exit", done))
    await this.send("browser.close").catch(() => undefined)
    await Promise.race([gone, sleep(5_000)])
    if (this.process.exitCode === null) this.process.kill()
    for (let i = 0; i < 20; i++)
      try { return rmSync(this.profile, { recursive: true, force: true }) } catch { await sleep(250) }
  }
}

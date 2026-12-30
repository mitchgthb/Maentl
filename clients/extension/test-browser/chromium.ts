import { spawn, type ChildProcess } from "node:child_process"
import { existsSync, mkdtempSync, rmSync } from "node:fs"
import { tmpdir } from "node:os"
import path from "node:path"
import type { Readable, Writable } from "node:stream"

// The Chrome and Edge installed on this computer, without a window and with an empty profile, driven over their own
// debugging connection (a pipe: the only way they still let a test load an extension). No package needed for it.
// They find only *.midiora.test and localhost, both this computer: a test that goes wrong cannot reach a real website.

const PLACES = {
  chrome: [process.env.CHROME_PATH ?? "", "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe", "/usr/bin/google-chrome", "/usr/bin/chromium", "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"],
  edge: ["C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe", "/usr/bin/microsoft-edge", "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge"],
}
export type Kind = keyof typeof PLACES
export const installed = (kind: Kind): string | undefined => PLACES[kind].find((p) => p && existsSync(p))

export const sleep = (ms: number) => new Promise<void>((done) => setTimeout(done, ms))

export async function until<T>(what: string, check: () => Promise<T | null | undefined | false>, ms = 15_000): Promise<T> {
  const end = Date.now() + ms
  for (;;) {
    const found = await check()
    if (found) return found
    if (Date.now() > end) throw new Error(`Waited in vain for: ${what}`)
    await sleep(100)
  }
}

/** What the test asks of a browser. */
export interface Driver {
  /** Gives the address of the extension's own pages. */
  install(folder: string): Promise<string>
  open(url: string, background?: boolean): Promise<string>
  navigate(page: string, url: string): Promise<void>
  front(page: string): Promise<void>
  /** Runs an expression in a page and gives its result. */
  run<T>(page: string, expression: string): Promise<T>
  close(): Promise<void>
}

interface Target { targetId: string; type: string; url: string }

export class Chromium implements Driver {
  private last = 0
  private readonly waiting = new Map<number, { resolve: (v: any) => void; reject: (e: Error) => void }>()
  private readonly sessions = new Map<string, string>()
  private readonly process: ChildProcess
  private readonly profile: string

  private constructor(process: ChildProcess, profile: string) {
    this.process = process
    this.profile = profile
    let rest = ""
    ;(process.stdio[4] as Readable).setEncoding("utf8").on("data", (text: string) => {
      const parts = (rest + text).split("\0")
      rest = parts.pop()!
      for (const part of parts) {
        const message = JSON.parse(part) as { id?: number; result?: unknown; error?: { message: string } }
        const wait = message.id === undefined ? undefined : this.waiting.get(message.id)
        if (!wait) continue
        this.waiting.delete(message.id!)
        if (message.error) wait.reject(new Error(message.error.message))
        else wait.resolve(message.result)
      }
    })
  }

  static start(kind: Kind): Chromium {
    const profile = mkdtempSync(path.join(tmpdir(), `midiora-${kind}-`))
    return new Chromium(spawn(installed(kind)!, [
      "--headless=new", "--remote-debugging-pipe", "--enable-unsafe-extension-debugging", `--user-data-dir=${profile}`, "--no-first-run", "--no-default-browser-check",
      "--disable-background-networking", "--disable-component-update", "--disable-sync", "--no-proxy-server", "--ignore-certificate-errors",
      "--host-resolver-rules=MAP *.midiora.test 127.0.0.1, MAP * ~NOTFOUND, EXCLUDE 127.0.0.1, EXCLUDE localhost", "about:blank",
    ], { stdio: ["ignore", "ignore", "ignore", "pipe", "pipe"] }), profile)
  }

  send(method: string, params: object = {}, sessionId?: string): Promise<any> {
    const id = ++this.last
    return new Promise((resolve, reject) => {
      const late = setTimeout(() => reject(new Error(`No answer to ${method}`)), 20_000)
      this.waiting.set(id, { resolve: (v) => { clearTimeout(late); resolve(v) }, reject: (e) => { clearTimeout(late); reject(e) } })
      ;(this.process.stdio[3] as Writable).write(`${JSON.stringify({ id, method, params, sessionId })}\0`)
    })
  }

  async targets(): Promise<Target[]> {
    return (await this.send("Target.getTargets")).targetInfos as Target[]
  }

  async attach(targetId: string): Promise<string> {
    const known = this.sessions.get(targetId)
    if (known) return known
    const { sessionId } = await this.send("Target.attachToTarget", { targetId, flatten: true })
    this.sessions.set(targetId, sessionId)
    return sessionId
  }

  async run<T>(targetId: string, expression: string): Promise<T> {
    const { result, exceptionDetails } = await this.send("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true, userGesture: true }, await this.attach(targetId))
    if (exceptionDetails) throw new Error(exceptionDetails.exception?.description ?? exceptionDetails.text)
    return result.value as T
  }

  async install(folder: string): Promise<string> {
    return `chrome-extension://${(await this.send("Extensions.loadUnpacked", { path: folder })).id}/`
  }
  async open(url: string, background = false): Promise<string> {
    return (await this.send("Target.createTarget", { url, background })).targetId as string
  }
  async navigate(page: string, url: string): Promise<void> { await this.send("Page.navigate", { url }, await this.attach(page)) }
  async front(page: string): Promise<void> { await this.send("Target.activateTarget", { targetId: page }) }

  async close(): Promise<void> {
    const gone = new Promise((done) => this.process.once("exit", done))
    await Promise.race([this.send("Browser.close").catch(() => undefined), sleep(2_000)])
    await Promise.race([gone, sleep(5_000)])
    if (this.process.exitCode === null) this.process.kill()
    for (let i = 0; i < 20; i++)
      try { return rmSync(this.profile, { recursive: true, force: true }) } catch { await sleep(250) }
  }
}

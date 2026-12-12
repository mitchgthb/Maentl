import { ext, type Message, type Reply, type Status, type TodayItem } from "./browser.ts"
import { validateServer } from "./core/api.ts"

// The popup: pair with a code, see the status, pause, and see (and remove before sending)
// what was captured today. Built with DOM calls and textContent only: page titles never
// become markup.

const root = document.getElementById("app") as HTMLElement

// Props are plain DOM properties (textContent, className, type, ...): never innerHTML.
type Props = Record<string, string | boolean | number>

function el<K extends keyof HTMLElementTagNameMap>(tag: K, props: Props = {}, ...children: (Node | string | null)[]): HTMLElementTagNameMap[K] {
  const node: HTMLElementTagNameMap[K] = document.createElement(tag)
  Object.assign(node, props)
  for (const child of children) if (child !== null) node.append(child)
  return node
}

async function send(message: Message): Promise<Reply> {
  return (await ext.runtime.sendMessage(message)) as Reply
}

const time = (iso: string) => new Date(iso).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })
const minutes = (item: TodayItem) => Math.max(1, Math.round((Date.parse(item.endedAt) - Date.parse(item.startedAt)) / 60_000))

function render(status: Status, error: string | null = null): void {
  root.replaceChildren(status.status === "not-paired" ? pairView(status, error) : pairedView(status, error))
}

async function act(message: Message): Promise<void> {
  const reply = await send(message)
  render(reply.status ?? (await refreshStatus()), reply.ok ? null : reply.error)
}

async function refreshStatus(): Promise<Status> {
  const reply = await send({ type: "status" })
  if (!reply.status) throw new Error("No status")
  return reply.status
}

function pairView(status: Status, error: string | null): HTMLElement {
  const server = el("input", { type: "url", placeholder: "https://taxflow.yourfirm.nl", required: true, id: "server" })
  const code = el("input", { type: "text", placeholder: "ABCD-EFGH", required: true, id: "code", autocomplete: "off", spellcheck: false })
  const message = el("p", { className: "error", textContent: error ?? status.lastError ?? "" })
  const button = el("button", { type: "submit", textContent: "Pair" })

  const form = el("form", {},
    el("h1", { textContent: "Pair this browser with TaxFlow" }),
    el("p", { className: "muted", textContent: "In TaxFlow, open Devices and click Pair a device. Type the address and the code shown there." }),
    el("label", { htmlFor: "server", textContent: "TaxFlow address" }), server,
    el("label", { htmlFor: "code", textContent: "Pairing code" }), code,
    button, message,
  )
  form.addEventListener("submit", (event) => {
    event.preventDefault()
    let origin: URL
    try {
      origin = new URL(validateServer(server.value))
    } catch (e) {
      message.textContent = e instanceof Error ? e.message : "Check the address."
      return
    }
    button.disabled = true
    message.textContent = ""
    // Firefox closes this popup to show the permission prompt. The background keeps the address and
    // code and finishes pairing when the permission is granted, so nothing has to be typed twice.
    void send({ type: "pair-pending", server: origin.origin, code: code.value }).catch(() => undefined)
    // Asked here, during the click (no await before it): browsers only show the prompt for a user action.
    ext.permissions.request({ origins: [`${origin.protocol}//${origin.hostname}/*`] })
      .then((granted) => {
        if (!granted) throw new Error("Without this permission the extension cannot send to TaxFlow.")
        return act({ type: "pair", server: origin.origin, code: code.value })
      })
      .catch((e: unknown) => {
        message.textContent = e instanceof Error ? e.message : "Pairing failed."
        button.disabled = false
      })
  })
  return form
}

function statusLine(status: Status): string {
  switch (status.status) {
    case "paused":
      if (status.pausedInWeb && status.pausedUntil === -1) return "Paused in TaxFlow, for all your devices. Resume it there under My data."
      return status.pausedUntil === -1
        ? "Paused until you resume."
        : `Paused${status.pausedInWeb ? " in TaxFlow, for all your devices," : ""} until ${new Date(status.pausedUntil ?? 0).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })}.`
    case "offline":
      return "TaxFlow cannot be reached. Activity is kept and sent later."
    default:
      return "Recording the firm's business sites while you work in this browser."
  }
}

function pairedView(status: Status, error: string | null): HTMLElement {
  const pause = (label: string, mins: number | null) => {
    const b = el("button", { type: "button", className: "secondary", textContent: label })
    b.addEventListener("click", () => void act({ type: "pause", minutes: mins }))
    return b
  }
  const resume = el("button", { type: "button", textContent: "Resume" })
  resume.addEventListener("click", () => void act({ type: "resume" }))
  const syncNow = el("button", { type: "button", className: "secondary", textContent: "Send now" })
  syncNow.addEventListener("click", () => void act({ type: "sync" }))
  const unpair = el("button", { type: "button", className: "link", textContent: "Unpair this browser" })
  unpair.addEventListener("click", () => {
    if (window.confirm("Unpair this browser? Activity not yet sent is deleted.")) void act({ type: "unpair" })
  })
  const open = el("a", { href: status.server ?? "#", target: "_blank", rel: "noopener noreferrer", textContent: "Open TaxFlow" })

  const list = el("ul", { className: "today" })
  for (const item of status.today) {
    const remove = item.sent
      ? el("span", { className: "muted", textContent: "sent" })
      : (() => {
          const b = el("button", { type: "button", className: "link", textContent: "Remove" })
          b.title = "Delete this block before it is sent"
          b.addEventListener("click", () => void act({ type: "remove", contentHash: item.contentHash }))
          return b
        })()
    list.append(el("li", {},
      el("span", { className: "when", textContent: `${time(item.startedAt)} · ${minutes(item)} min` }),
      el("span", { className: "what", textContent: item.title ?? "(no title)", title: item.reference ?? "" }),
      remove,
    ))
  }
  if (status.today.length === 0) list.append(el("li", { className: "muted", textContent: "Nothing recorded today yet." }))

  const sites = el("details", {},
    el("summary", { textContent: `Business sites (${status.businessSites.length})` }),
    el("p", { className: "muted", textContent: "These sites are recorded with page title and address. Every other site only as \"Other browsing\", without address. Private windows are never recorded. Your firm admin sets this list in TaxFlow." }),
    el("p", { textContent: status.businessSites.join(", ") || "None." }),
  )

  return el("div", {},
    el("h1", { textContent: "TaxFlow" }),
    el("p", { className: "muted", textContent: status.userEmail ? `Signed in as ${status.userEmail}` : "" }),
    el("p", { className: `status ${status.status}`, textContent: statusLine(status) }),
    error ? el("p", { className: "error", textContent: error }) : null,
    el("div", { className: "row" },
      ...(status.pausedInWeb ? [] : status.status === "paused" ? [resume] : [pause("Pause 15 min", 15), pause("Pause 1 hour", 60), pause("Until I resume", null)]),
    ),
    el("h2", { textContent: "Today" }),
    list,
    el("div", { className: "row" }, syncNow, open),
    sites,
    unpair,
  )
}

refreshStatus()
  .then((s) => render(s))
  .catch(() => root.replaceChildren(el("p", { className: "error", textContent: "The extension could not start. Reload it from the extensions page." })))

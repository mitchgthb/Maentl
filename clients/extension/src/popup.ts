import { ext, type Message, type Reply, type Status, type TodayItem } from "./browser.ts"
import { validateServer } from "./core/api.ts"
import { language, shownMessage, tr } from "./core/texts.ts"

// The popup: pair with a code, see the status, pause, and see (and remove before sending)
// what was captured today. Built with DOM calls and textContent only: page titles never
// become markup.

const root = document.getElementById("app") as HTMLElement
root.lang = language // for screen readers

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

const clock = (at: string | number) => new Date(at).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })
const minutes = (item: TodayItem) => Math.max(1, Math.round((Date.parse(item.endedAt) - Date.parse(item.startedAt)) / 60_000))

/** The last few, and everything not sent yet: that can only be removed here. */
const LAST = 5
const shownItems = (today: TodayItem[]) => today.filter((item, i) => i < LAST || !item.sent)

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
  const server = el("input", { type: "url", placeholder: tr("https://midiora.yourfirm.nl"), required: true, id: "server" })
  const code = el("input", { type: "text", placeholder: "ABCD-EFGH", required: true, id: "code", autocomplete: "off", spellcheck: false })
  const message = el("p", { className: "error", textContent: shownMessage(error ?? status.lastError ?? "") })
  const button = el("button", { type: "submit", textContent: tr("Pair") })

  const form = el("form", {},
    el("h1", { textContent: tr("Pair this browser with Midiora") }),
    el("p", { className: "muted", textContent: tr("In Midiora, open Devices and click Pair a device. Type the address and the code shown there.") }),
    el("label", { htmlFor: "server", textContent: tr("Midiora address") }), server,
    el("label", { htmlFor: "code", textContent: tr("Pairing code") }), code,
    button, message,
  )
  form.addEventListener("submit", (event) => {
    event.preventDefault()
    let origin: URL
    try {
      origin = new URL(validateServer(server.value))
    } catch (e) {
      message.textContent = e instanceof Error ? shownMessage(e.message) : tr("Check the address.")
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
        if (!granted) throw new Error("Without this permission the extension cannot send to Midiora.")
        return act({ type: "pair", server: origin.origin, code: code.value })
      })
      .catch((e: unknown) => {
        message.textContent = e instanceof Error ? shownMessage(e.message) : tr("Pairing failed.")
        button.disabled = false
      })
  })
  return form
}

function statusLine(status: Status): string {
  switch (status.status) {
    case "paused":
      if (status.pausedInWeb && status.pausedUntil === -1) return tr("Paused in Midiora, for all your devices. Resume it there under My data.")
      if (status.pausedUntil === -1) return tr("Paused until you resume.")
      return status.pausedInWeb
        ? tr("Paused in Midiora, for all your devices, until {0}.", clock(status.pausedUntil ?? 0))
        : tr("Paused until {0}.", clock(status.pausedUntil ?? 0))
    case "offline":
      return tr("Midiora cannot be reached. Activity is kept and sent later.")
    default:
      return tr("Recording the firm's business sites while you work in this browser.")
  }
}

function pairedView(status: Status, error: string | null): HTMLElement {
  const pause = (label: string, mins: number | null) => {
    const b = el("button", { type: "button", className: "secondary", textContent: label })
    b.addEventListener("click", () => void act({ type: "pause", minutes: mins }))
    return b
  }
  const resume = el("button", { type: "button", textContent: tr("Resume") })
  resume.addEventListener("click", () => void act({ type: "resume" }))
  const syncNow = el("button", { type: "button", className: "secondary", textContent: tr("Send now") })
  syncNow.addEventListener("click", () => void act({ type: "sync" }))
  const unpair = el("button", { type: "button", className: "link", textContent: tr("Unpair this browser") })
  unpair.addEventListener("click", () => {
    if (window.confirm(tr("Unpair this browser? Activity not yet sent is deleted."))) void act({ type: "unpair" })
  })
  const open = el("a", { href: status.server ?? "#", target: "_blank", rel: "noopener noreferrer", textContent: tr("Open Midiora") })

  const list = el("ul", { className: "today" })
  const items = shownItems(status.today)
  for (const item of items) {
    const remove = item.sent
      ? el("span", { className: "muted", textContent: tr("sent") })
      : (() => {
          const b = el("button", { type: "button", className: "link", textContent: tr("Remove") })
          b.title = tr("Delete this block before it is sent")
          b.addEventListener("click", () => void act({ type: "remove", contentHash: item.contentHash }))
          return b
        })()
    list.append(el("li", {},
      el("span", { className: "when", textContent: tr("{0} · {1} min", clock(item.startedAt), minutes(item)) }),
      el("span", { className: "what", textContent: item.title ?? tr("(no title)"), title: [item.title, item.reference].filter(Boolean).join("\n") }),
      remove,
    ))
  }
  if (status.today.length === 0) list.append(el("li", { className: "muted", textContent: tr("Nothing recorded today yet.") }))

  // My data in Midiora has the whole day, of all devices.
  const all = status.server && items.length < status.today.length
    ? el("a", { href: new URL("/account/data", status.server).href, target: "_blank", rel: "noopener noreferrer", textContent: tr("Show the whole day in Midiora") })
    : null

  const sites = el("details", {},
    el("summary", { textContent: tr("Business sites ({0})", status.businessSites.length) }),
    el("p", { className: "muted", textContent: tr("These sites are recorded with page title and address. Every other site only as \"Other browsing\", without address. Private windows are never recorded. Your firm admin sets this list in Midiora.") }),
    el("p", { textContent: status.businessSites.join(", ") || tr("None.") }),
  )

  return el("div", {},
    el("h1", { textContent: "Midiora" }),
    el("p", { className: "muted", textContent: status.userEmail ? tr("Signed in as {0}", status.userEmail) : "" }),
    el("p", { className: `status ${status.status}`, textContent: statusLine(status) }),
    error ? el("p", { className: "error", textContent: shownMessage(error) }) : null,
    el("div", { className: "row" },
      ...(status.pausedInWeb ? [] : status.status === "paused" ? [resume] : [pause(tr("Pause 15 min"), 15), pause(tr("Pause 1 hour"), 60), pause(tr("Until I resume"), null)]),
    ),
    el("h2", { textContent: tr("Today") }),
    list,
    all ? el("p", { className: "all" }, all) : null,
    el("div", { className: "row" }, syncNow, open),
    sites,
    unpair,
  )
}

refreshStatus()
  .then((s) => render(s))
  .catch(() => root.replaceChildren(el("p", { className: "error", textContent: tr("The extension could not start. Reload it from the extensions page.") })))

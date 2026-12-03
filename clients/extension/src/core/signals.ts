import { redactBsns } from "./redact.ts"

// Client identifiers in page titles, as "kind:value" signals (same kinds and rules as the
// desktop app and the server): labelled KvK numbers, VAT numbers, e-mail addresses and domains.

export const MAX_SIGNALS = 20
const MAX_VALUE_LENGTH = 120

// Free-mail domains say nothing about the client; the address itself still does.
const FREE_MAIL = new Set([
  "gmail.com", "googlemail.com", "hotmail.com", "hotmail.nl", "outlook.com", "outlook.nl", "live.com", "live.nl",
  "msn.com", "yahoo.com", "yahoo.nl", "icloud.com", "me.com", "ziggo.nl", "kpnmail.nl", "planet.nl", "home.nl",
  "xs4all.nl", "casema.nl", "chello.nl", "hetnet.nl", "upcmail.nl", "telfort.nl", "tele2.nl", "online.nl", "proton.me", "protonmail.com",
])

// "KvK 12345678", "KvK-nummer: 12345678": only labelled numbers, never bare 8 digits.
const KVK = /\bkvk(?:[\s-]*(?:nummer|nr\.?|no\.?))?[\s:.-]*([0-9]{8})(?![0-9])/gi
const VAT = /\bNL[\s.]?([0-9]{9})[\s.]?B[\s.]?([0-9]{2})\b/gi
const EMAIL = /\b[A-Z0-9._%+-]+@([A-Z0-9-]+(?:\.[A-Z0-9-]+)*\.[A-Z]{2,24})\b/gi

export function fromText(text: string | null | undefined): string[] {
  if (!text || !text.trim()) return []
  const safe = redactBsns(text)
  const out: string[] = []
  for (const m of safe.matchAll(KVK)) out.push(`kvk:${m[1]}`)
  for (const m of safe.matchAll(VAT)) out.push(`vat:NL${m[1]}B${m[2]}`)
  for (const m of safe.matchAll(EMAIL)) {
    const domain = m[1].toLowerCase()
    out.push(`email:${m[0].toLowerCase()}`)
    if (!FREE_MAIL.has(domain)) out.push(`domain:${domain}`)
  }
  return out
}

const RANK: Record<string, number> = { client: 0, kvk: 1, vat: 2, domain: 3, email: 4 }

/** Distinct, valid, never a BSN, strongest kinds first, at most 20. */
export function normalize(signals: Iterable<string>): string[] {
  const seen = new Set<string>()
  const out: string[] = []
  for (const raw of signals) {
    let s = raw.trim()
    if (s.length <= 3 || s.length > MAX_VALUE_LENGTH + 10 || !s.includes(":")) continue
    if (redactBsns(s) !== s) continue
    if (s.length > MAX_VALUE_LENGTH) s = s.slice(0, MAX_VALUE_LENGTH)
    const key = s.toLowerCase()
    if (seen.has(key)) continue
    seen.add(key)
    out.push(s)
  }
  const rank = (s: string) => RANK[s.split(":", 1)[0]] ?? 5
  return out.sort((a, b) => rank(a) - rank(b)).slice(0, MAX_SIGNALS)
}

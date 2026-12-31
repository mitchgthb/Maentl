import { nl } from "./nl.ts"
import { nlServer } from "./nlServer.ts"

// The texts are written in English in the code; the Dutch is in nl.ts, by the English text. No library: a list and
// the two functions below. Everything stays text (React escapes it), and nothing is loaded from elsewhere.
// test/i18n.test.ts checks that every text has its Dutch.

export type Language = "en" | "nl"

const storageKey = "midiora.language"

/** What someone chose in this browser, or else the browser's own language. English outside a browser (the tests). */
const chosen = (): Language => {
  if (typeof document === "undefined") return "en"
  try {
    const stored = window.localStorage.getItem(storageKey)
    if (stored === "en" || stored === "nl") return stored
  } catch {
    // Storage is switched off.
  }
  return navigator.language.toLowerCase().startsWith("nl") ? "nl" : "en"
}

export const language = chosen()

/** For the names of days and months. */
export const locale = language === "nl" ? "nl-NL" : "en-GB"

/** Kept in this browser only. Loads the page again, so every text follows, also the ones made once at the start. */
export const chooseLanguage = (value: Language) => {
  try {
    window.localStorage.setItem(storageKey, value)
  } catch {
    return // Without storage the choice would be gone after loading again.
  }
  window.location.reload()
}

type Value = string | number | boolean | null | undefined

const lookUp = (list: Record<string, string>, text: string): string | undefined => (Object.prototype.hasOwnProperty.call(list, text) ? list[text] : undefined)

/** The text in the chosen language, without filling in anything. */
export const translated = (text: string): string => (language === "nl" ? (lookUp(nl, text) ?? text) : text)

/** The text in the chosen language, with {0}, {1}, … filled in. */
export const tr = (text: string, ...values: Value[]): string =>
  translated(text).replace(/\{(\d)\}/g, (_, i: string) => {
    const value = values[Number(i)]
    return value === null || value === undefined || typeof value === "boolean" ? "" : String(value)
  })

const escape = (text: string) => text.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")

/** The server's sentences that have something filled in, as patterns; made when the first one is needed. */
let patterns: { pattern: RegExp; dutch: string }[] | undefined

/** Turns one sentence of the server into Dutch; one that is not in the list stays as it is. */
export const toDutch = (text: string): string => {
  const known = lookUp(nlServer, text)
  if (known !== undefined) return known
  if (text.length > 600) return text
  patterns ??= Object.entries(nlServer)
    .filter(([english]) => /\{\d\}/.test(english))
    .map(([english, dutch]) => ({ pattern: new RegExp(`^${english.split(/\{\d\}/).map(escape).join("(.+?)")}$`, "s"), dutch }))
  for (const { pattern, dutch } of patterns) {
    const found = pattern.exec(text)
    if (found) return dutch.replace(/\{(\d)\}/g, (_, i: string) => found[Number(i) + 1] ?? "")
  }
  return text
}

/** A message of the server (always English) in the chosen language. */
export const fromServer = (text: string): string => (language === "nl" ? toDutch(text) : text)

/** A recorded title as people read it: the extension stores every site that is not for work under one English name. */
export const recordedTitle = (title: string | null): string | null => (title === "Other browsing" ? tr("Other browsing") : title)

/** Why something was suggested: several reasons, with "; " in between. */
export const reasonFromServer = (text: string): string => (language === "nl" ? text.split("; ").map(toDutch).join("; ").replace(/other browsing/g, "overig browsen") : text)

// Cleans text before it is stored or sent: BSNs are replaced, URL query strings and fragments
// (which can hold tokens or personal numbers) are cut off. Same rules as the desktop app; the
// server repeats the BSN check as a second line of defence.

export const BSN_MARKER = "[bsn]"

const BSN_CANDIDATE = /(?<![0-9])[0-9]{4}[ .-]?[0-9]{2}[ .-]?[0-9]{3}(?![0-9])/g
const URL_WITH_QUERY = /\b(https?:\/\/[^\s?#]+)[?#]\S*/gi

/** 9 digits passing the Dutch "elfproef" (same rule as the server). */
export function looksLikeBsn(candidate: string): boolean {
  const digits = candidate.replace(/[^0-9]/g, "")
  if (digits.length !== 9) return false
  let sum = 0
  for (let i = 0; i < 8; i++) sum += Number(digits[i]) * (9 - i)
  sum -= Number(digits[8])
  return sum % 11 === 0
}

export function redactBsns(text: string): string {
  return text.replace(BSN_CANDIDATE, (m) => (looksLikeBsn(m) ? BSN_MARKER : m))
}

export function stripUrlQueries(text: string): string {
  return text.replace(URL_WITH_QUERY, (_m, base: string) => base)
}

/** Everything that leaves the extension as a title or reference goes through here. */
export function clean(text: string | null | undefined, maxLength: number): string | null {
  if (!text) return null
  // First the characters nobody sees: one in the middle would hide a BSN from the check.
  const cleaned = stripUrlQueries(redactBsns(oneLine(text)))
  return cleaned ? cut(cleaned, maxLength) : null
}

/** Without invisible characters and halves of characters, and with a space for each line break or control character. */
export function oneLine(text: string, maxLength = Infinity): string {
  return cut(text.replace(/\p{Cc}/gu, " ").replace(/[\p{Cs}\u200B-\u200F\u202A-\u202E\u2060-\u2069\uFEFF]/gu, "").trim(), maxLength)
}

// Not through the middle of a character of two halves, such as an emoji: the server refuses half a one, with all that is sent along.
function cut(text: string, max: number): string {
  if (text.length <= max) return text
  return text.slice(0, /[\uD800-\uDBFF]/.test(text[max - 1]) ? max - 1 : max)
}

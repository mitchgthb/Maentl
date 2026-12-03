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
  if (!text || !text.trim()) return null
  const cleaned = stripUrlQueries(redactBsns(text.trim()))
  return cleaned.length <= maxLength ? cleaned : cleaned.slice(0, maxLength)
}

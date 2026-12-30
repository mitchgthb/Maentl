import { BSN_MARKER, oneLine, redactBsns } from "./redact.ts"

/** Where a page is: its host (without "www.") and the address without query string, fragment or sign-in details. */
export interface PageAddress {
  host: string
  reference: string
}

/** Only ordinary web pages (http and https); browser pages, files and extensions are never recorded. */
export function pageAddress(url: string | null | undefined): PageAddress | null {
  if (!url) return null
  let parsed: URL
  try {
    parsed = new URL(url)
  } catch {
    return null
  }
  if (parsed.protocol !== "https:" && parsed.protocol !== "http:") return null
  const host = parsed.hostname.toLowerCase().replace(/^www\./, "")
  if (!host) return null
  // origin + path only: no user:password@, no ?query, no #fragment.
  let path = redactBsns(parsed.pathname)
  try {
    // In an address a space is %20: a BSN written with spaces shows only after decoding.
    const readable = oneLine(decodeURIComponent(path))
    if (redactBsns(readable) !== readable) path = `/${BSN_MARKER}`
  } catch { /* no valid encoding: checked as it is */ }
  const reference = `${parsed.protocol}//${redactBsns(parsed.host)}${path}`.slice(0, 1000)
  return { host, reference }
}

/**
 * A page without a title (or that is still loading) gets its address as the title from the browser, often without
 * https:// and with the query string, which can hold a token. Then only the part before that is kept.
 */
export function withoutQuery(title: string | null | undefined): string | null {
  if (!title) return null
  const address = /^\s*(?:https?:\/\/)?[^\s/?#]+[.:][^\s/?#]+(?:\/[^?#]*)?(?=[?#])/i.exec(title)
  return address ? address[0] : title
}

/** True when the host is one of the firm's business sites or a subdomain of one. */
export function isBusinessSite(host: string, domains: readonly string[]): boolean {
  return domains.some((d) => host === d || host.endsWith(`.${d}`))
}

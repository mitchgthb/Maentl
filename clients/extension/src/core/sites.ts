import { redactBsns } from "./redact.ts"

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
  const reference = redactBsns(`${parsed.protocol}//${parsed.host}${parsed.pathname}`).slice(0, 1000)
  return { host, reference }
}

/** True when the host is one of the firm's business sites or a subdomain of one. */
export function isBusinessSite(host: string, domains: readonly string[]): boolean {
  return domains.some((d) => host === d || host.endsWith(`.${d}`))
}

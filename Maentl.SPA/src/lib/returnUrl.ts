/** Stands for our own site: only used to see where a browser would take an address. */
const here = "https://midiora.invalid"

/**
 * Where the login page may go afterwards: a page of this site, or the start page. Otherwise a link to our
 * login page could send someone on to a copy of it.
 *
 * Browsers read "\" as "/" and skip tabs and line ends, so "/<tab>/evil.example" is another site to them.
 * No address of ours has such characters, so any of them refuses the whole address.
 */
export const safeReturnUrl = (value: string | null): string => {
  if (!value || !/^\/[\x21-\x5b\x5d-\x7e]*$/.test(value)) return "/"
  try {
    const url = new URL(value, here)
    // Also what is left after "/./" and "/../" may not start with "//".
    return url.origin === here && !url.pathname.includes("//") ? value : "/"
  } catch {
    return "/"
  }
}

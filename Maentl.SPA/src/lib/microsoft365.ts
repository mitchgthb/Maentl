import { tr } from "./i18n.ts"

const signInHost = "https://login.microsoftonline.com/"

/** Leaves for Microsoft's own sign-in page, and for no other address, whatever the answer said. */
export const goToMicrosoft = (url: string) => {
  if (!url.startsWith(signInHost)) throw new Error(tr("That is not Microsoft's sign-in page."))
  window.location.assign(url)
}

/** What Microsoft sent back, after the # so that it reached no server. */
export const readAnswer = (hash: string): { code: string; state: string } | "refused" | null => {
  const answer = new URLSearchParams(hash.replace(/^#/, ""))
  const code = answer.get("code")
  const state = answer.get("state")
  if (answer.has("error")) return "refused"
  return code && state ? { code, state } : null
}

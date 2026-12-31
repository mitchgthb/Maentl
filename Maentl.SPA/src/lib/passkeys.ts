import { tr } from "./i18n.ts"

// Passkeys in the browser. The browser itself ties a passkey to this site; the server checks the answer.

export const passkeysSupported = (): boolean =>
  typeof PublicKeyCredential !== "undefined" && "parseRequestOptionsFromJSON" in PublicKeyCredential

const readable = (error: unknown): Error => {
  const name = error instanceof DOMException ? error.name : ""
  if (name === "NotAllowedError" || name === "AbortError") return new Error(tr("Cancelled, or it took too long. Try again."))
  if (name === "InvalidStateError") return new Error(tr("This device already has a passkey for your account."))
  return new Error(tr("This browser or device could not use a passkey."))
}

/** Asks the device for a passkey of this site. */
export const askPasskey = async (options: PublicKeyCredentialRequestOptionsJSON): Promise<unknown> => {
  try {
    const credential = await navigator.credentials.get({ publicKey: PublicKeyCredential.parseRequestOptionsFromJSON(options) })
    return (credential as PublicKeyCredential).toJSON()
  } catch (error) {
    throw readable(error)
  }
}

/** Has the device make a new passkey. */
export const createPasskey = async (options: PublicKeyCredentialCreationOptionsJSON): Promise<unknown> => {
  try {
    const credential = await navigator.credentials.create({ publicKey: PublicKeyCredential.parseCreationOptionsFromJSON(options) })
    return (credential as PublicKeyCredential).toJSON()
  } catch (error) {
    throw readable(error)
  }
}

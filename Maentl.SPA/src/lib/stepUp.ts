// Some actions need a second factor from the last few minutes (the API decides which). When the API
// says so, the request waits here, the dialog asks for a code or passkey, and the request goes again.

type Ask = () => Promise<boolean>

let ask: Ask | null = null
let open: Promise<boolean> | null = null

/** The dialog registers itself here while it is on the page. */
export const onStepUp = (handler: Ask) => {
  ask = handler
  return () => {
    if (ask === handler) ask = null
  }
}

/** True once the person confirmed. Requests that need it at the same time share one dialog. */
const confirmItIsYou = (): Promise<boolean> => {
  open ??= (ask?.() ?? Promise.resolve(false)).finally(() => {
    open = null
  })
  return open
}

/** Sends the request; when only a fresh second factor is missing, asks for it and sends it once more. */
export const fetchWithStepUp = async (send: () => Promise<Response>): Promise<Response> => {
  const response = await send()
  if (response.status !== 403) return response
  const problem = (await response.clone().json().catch(() => null)) as { code?: string } | null
  return problem?.code === "step_up_required" && (await confirmItIsYou()) ? send() : response
}

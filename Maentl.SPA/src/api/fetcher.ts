// The one place the generated API client goes through.
// Same origin only, the session cookie is sent by the browser, every request carries the
// CSRF header, and errors become ApiError with the server's safe message.

import { fetchWithStepUp } from "@/lib/stepUp"

export class ApiError extends Error {
  readonly status: number
  /** Field errors from ASP.NET Core validation, keyed by field name. */
  readonly fieldErrors: Record<string, string[]>

  constructor(status: number, message: string, fieldErrors: Record<string, string[]> = {}) {
    super(message)
    this.status = status
    this.fieldErrors = fieldErrors
  }
}

interface Problem {
  title?: string
  errors?: Record<string, string[]>
}

export const apiFetch = async <T>(url: string, init: RequestInit = {}): Promise<T> => {
  // Only paths on this origin, never absolute URLs.
  if (!url.startsWith("/")) throw new Error(`Refusing non-relative API URL: ${url}`)

  const headers = new Headers(init.headers)
  headers.set("X-CSRF", "1")
  const response = await fetchWithStepUp(() => fetch(url, { ...init, headers, credentials: "same-origin" }))

  const type = response.headers.get("content-type") ?? ""
  const body: unknown =
    response.status === 204 ? undefined : type.includes("json") ? await response.json() : await response.text()

  if (!response.ok) {
    if (response.status === 401) window.dispatchEvent(new Event("midiora:unauthorized"))
    const problem = (typeof body === "object" && body !== null ? body : {}) as Problem
    throw new ApiError(response.status, problem.title ?? `Request failed (${response.status}).`, problem.errors ?? {})
  }

  // Shape the generated fetch client expects: { data, status, headers }.
  return { data: body, status: response.status, headers: response.headers } as T
}

export default apiFetch

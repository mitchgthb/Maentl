import type { FieldErrors, FieldValues, Resolver } from "react-hook-form"
import type { ZodType, core } from "zod"
import { ApiError } from "@/api/fetcher"

/**
 * Form resolver that validates the request body exactly as it will be sent, with the Zod schema
 * Orval generated from the server's validation attributes. The form keeps its own friendly shape
 * (text inputs, comma lists); `toPayload` turns it into the request body first.
 * Errors land on the form field with the same name as the body property, or the one `fieldFor` names.
 */
export function payloadResolver<TForm extends FieldValues, TOut>(
  schema: ZodType<TOut>,
  toPayload: (values: TForm) => unknown,
  fieldFor: Record<string, keyof TForm & string> = {},
): Resolver<TForm, unknown, TOut> {
  return async (values) => {
    const result = schema.safeParse(toPayload(values))
    if (result.success) return { values: result.data, errors: {} }

    const errors: Record<string, { type: string; message: string }> = {}
    for (const issue of result.error.issues) {
      const property = String(issue.path[0] ?? "root")
      const field = fieldFor[property] ?? property
      errors[field] ??= { type: "validation", message: friendlyMessage(issue, property) }
    }
    return { values: {}, errors: errors as FieldErrors<TForm> }
  }
}

/** What a value with the wrong shape should look like, by request property. */
const shapeHints: Record<string, string> = {
  clientNumber: "Use letters, digits and . _ / - only (up to 50).",
  kvkNumber: "A KvK number is 8 digits.",
  vatNumber: "A Dutch VAT number looks like NL123456789B01.",
  email: "Enter an e-mail address like name@firm.nl.",
  folderPatterns: "Folder names are 3 to 100 characters, without \\ / : * ? \" < > |.",
  code: "Use the letters and digits of the pairing code.",
}

/** Zod's own messages ("Invalid string: must match pattern /^...$/") are for developers; these are for people. */
export function friendlyMessage(issue: core.$ZodIssue, property: string): string {
  switch (issue.code) {
    case "invalid_format":
      return shapeHints[property] ?? "Contains characters that are not allowed here (control or invisible characters)."
    case "too_big":
      return issue.origin === "string"
        ? `At most ${issue.maximum} characters.`
        : issue.origin === "array" || issue.origin === "set"
          ? `At most ${issue.maximum} entries.`
          : `At most ${issue.maximum}.`
    case "too_small":
      return issue.origin === "string"
        ? Number(issue.minimum) <= 1
          ? "Required."
          : `At least ${issue.minimum} characters.`
        : `At least ${issue.minimum}.`
    case "invalid_type":
      return issue.expected === "number" ? "Enter a number." : "Required."
    default:
      return issue.message
  }
}

/** Empty text box → null, otherwise the trimmed text. */
export const blankToNull = (value: string | null | undefined): string | null => {
  const trimmed = (value ?? "").trim()
  return trimmed === "" ? null : trimmed
}

/** "a.nl, b.nl" → ["a.nl", "b.nl"]. */
export const splitList = (value: string | null | undefined): string[] =>
  (value ?? "")
    .split(/[,;\s]+/)
    .map((s) => s.trim())
    .filter(Boolean)

/** "1001 Jansen, 1001-Jansen" → ["1001 Jansen", "1001-Jansen"]: like splitList, but spaces stay inside a name. */
export const splitNames = (value: string | null | undefined): string[] =>
  (value ?? "")
    .split(/[,;\n]/)
    .map((s) => s.trim())
    .filter(Boolean)

/** Empty number box → null, otherwise the number (NaN stays NaN so validation reports it). */
export const toNumberOrNull = (value: string | number | null | undefined): number | null =>
  value === "" || value === null || value === undefined ? null : Number(value)

/** A readable message for any error from the API or the network. */
export const errorMessage = (error: unknown): string => {
  if (error instanceof ApiError) {
    const fields = Object.entries(error.fieldErrors).map(([field, messages]) => `${field}: ${messages.join(" ")}`)
    return fields.length ? `${error.message} ${fields.join(" ")}` : error.message
  }
  return "Something went wrong. Try again."
}

export const formatMoney = (amount: number | null | undefined): string =>
  amount === null || amount === undefined
    ? "—"
    : new Intl.NumberFormat("nl-NL", { style: "currency", currency: "EUR" }).format(amount)

export const formatMinutes = (minutes: number): string => {
  const h = Math.floor(minutes / 60)
  const m = minutes % 60
  return h ? `${h}u ${String(m).padStart(2, "0")}m` : `${m}m`
}

/** Local date as yyyy-MM-dd (what the API's DateOnly expects). */
export const isoDate = (date: Date): string => {
  const pad = (n: number) => String(n).padStart(2, "0")
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`
}

/** A day some days later, or earlier with a negative number. At noon, so a clock change never moves the date. */
export const addDays = (day: string, days: number): string => {
  const date = new Date(`${day}T12:00:00`)
  date.setDate(date.getDate() + days)
  return isoDate(date)
}

/** The first day of this month, or of one some months later or earlier. */
export const monthStart = (months = 0): string => {
  const now = new Date()
  return isoDate(new Date(now.getFullYear(), now.getMonth() + months, 1))
}

/** "63%", or a dash when there is nothing to divide. */
export const formatShare = (part: number, whole: number): string => (whole > 0 ? `${Math.round((part / whole) * 100)}%` : "–")

export const formatTime = (value: string | null): string =>
  value ? new Intl.DateTimeFormat("nl-NL", { dateStyle: "short", timeStyle: "short" }).format(new Date(value)) : "—"

export const formatDay = (value: string | null): string =>
  value ? new Intl.DateTimeFormat("nl-NL", { dateStyle: "medium" }).format(new Date(value)) : "—"

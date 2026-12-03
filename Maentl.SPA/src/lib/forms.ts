import type { FieldErrors, FieldValues, Resolver } from "react-hook-form"
import type { ZodType } from "zod"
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
      errors[field] ??= { type: "validation", message: issue.message }
    }
    return { values: {}, errors: errors as FieldErrors<TForm> }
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

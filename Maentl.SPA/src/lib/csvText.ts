import { language, tr } from "./i18n.ts"

/** What to show for the values of a column, by the heading the server gives it. */
export type CsvValues = Record<string, (value: string) => string>

/** One cell of the server's files (BL/Csv.cs): empty, or between quotes with "" for a quote. Then ; or the end of the line. */
const cell = /(?:"([^"]*(?:""[^"]*)*)")?(;|\r\n)/y

const quoted = (value: string) => `"${value.replace(/"/g, '""')}"`

/**
 * The headings through `heading`, and the values of the columns named in `values`. Every other cell stays exactly as the
 * server wrote it, so what it did to keep Excel from running a formula stays too. A file that looks different is not touched.
 */
export const rewriteCsv = (text: string, heading: (name: string) => string, values: CsvValues = {}): string => {
  const changes = new Map(Object.entries(values))
  const headings: string[] = []
  const out: string[] = []
  let first = true
  let column = 0
  cell.lastIndex = 0
  while (cell.lastIndex < text.length) {
    const found = cell.exec(text)
    if (!found) return text
    const [whole, inside, end] = found
    const value = inside?.replace(/""/g, '"')
    if (first && value !== undefined) headings.push(value)
    const change = first ? heading : changes.get(headings[column] ?? "")
    const changed = value === undefined || !change ? value : change(value)
    out.push(changed === undefined || changed === value ? whole : quoted(changed) + end)
    column++
    if (end !== ";") {
      first = false
      column = 0
    }
  }
  return out.join("")
}

/** A file of the server (always English) in the chosen language. */
export const csvFromServer = (text: string, values?: CsvValues): string => (language === "nl" ? rewriteCsv(text.replace(/^\uFEFF/, ""), (name) => tr(name), values) : text)

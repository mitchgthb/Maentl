/** Hands a CSV answer of the API to the browser as a file. */
export const saveCsv = (text: string, name: string) => {
  const file = new Blob(["\uFEFF", text], { type: "text/csv" }) // the mark tells Excel it is UTF-8
  const link = document.createElement("a")
  link.href = URL.createObjectURL(file)
  link.download = name
  link.click()
  window.setTimeout(() => URL.revokeObjectURL(link.href), 10_000)
}

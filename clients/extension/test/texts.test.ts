import assert from "node:assert/strict"
import { readFileSync } from "node:fs"
import { test } from "node:test"
import { inDutch, nl, nlMessages } from "../src/core/texts.ts"

const read = (file: string) => readFileSync(new URL(`../src/${file}`, import.meta.url), "utf8")
const places = (text: string) => [...new Set(text.match(/\{\d\}/g))].sort().join()

test("every text has its Dutch, with the same places to fill in", () => {
  const used = ["popup.ts", "background.ts"].flatMap((f) => [...read(f).matchAll(/\btr\(("(?:[^"\\]|\\.)*")/g)].map((m) => JSON.parse(m[1]) as string))
  assert.ok(used.length > 30)
  assert.deepEqual(used.filter((text) => !Object.hasOwn(nl, text)), [])
  for (const [english, dutch] of [...Object.entries(nl), ...Object.entries(nlMessages)]) assert.equal(places(dutch), places(english), english)
})

test("every message has its Dutch", () => {
  // The sentences in the code, outside comments.
  const made = ["background.ts", "core/api.ts", "core/queue.ts"].flatMap((f) =>
    [...read(f).replace(/^\s*(\/\/|\/?\*).*$/gm, "").matchAll(/["`]([A-Z][^"`\n]* [^"`\n]*\.)["`]/g)].map((m) => m[1].replace(/\$\{[^}]+\}/g, "{0}")))
  assert.ok(made.length > 10)
  assert.deepEqual(made.filter((text) => !Object.hasOwn(nlMessages, text)), [])
})

test("a status of the server is put in the Dutch sentence, and an unknown message stays", () => {
  assert.equal(inDutch("Midiora answered 503. Try again later."), "Midiora antwoordde 503. Probeer het later opnieuw.")
  assert.equal(inDutch("Something new."), "Something new.")
})

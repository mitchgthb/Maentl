import assert from "node:assert/strict"
import { readdirSync, readFileSync } from "node:fs"
import { join } from "node:path"
import { test } from "node:test"
import { ActivitySource } from "../src/api/generated/model/activitySource.ts"
import { ImportRowStatus } from "../src/api/generated/model/importRowStatus.ts"
import { TimeEntryStatus } from "../src/api/generated/model/timeEntryStatus.ts"
import { reasonFromServer, toDutch, tr } from "../src/lib/i18n.ts"
import { nl } from "../src/lib/nl.ts"
import { nlServer } from "../src/lib/nlServer.ts"

const files = (folder: string, extension: RegExp, skip: RegExp): { path: string; text: string }[] =>
  readdirSync(folder, { withFileTypes: true }).flatMap((f) => {
    const path = join(folder, f.name)
    if (skip.test(path)) return []
    return f.isDirectory() ? files(path, extension, skip) : extension.test(f.name) ? [{ path, text: readFileSync(path, "utf8") }] : []
  })

const holes = (text: string) => [...new Set(text.match(/\{\d\}/g))].sort().join()

test("every text in the web app has its Dutch, with the same places to fill in", () => {
  const used = files("src", /\.tsx?$/, /generated|nl(Server)?\.ts|i18n\.ts|trNodes\.ts/).flatMap(({ text }) =>
    [...text.matchAll(/\btr(?:Nodes)?\(\s*("(?:[^"\\]|\\.)*")/g)].map((m) => JSON.parse(m[1]) as string),
  )
  assert.ok(used.length > 700)
  assert.deepEqual(used.filter((text) => !Object.hasOwn(nl, text)), [])
  for (const [english, dutch] of [...Object.entries(nl), ...Object.entries(nlServer)]) assert.equal(holes(dutch), holes(english), english)
})

test("words that are looked up by name have their Dutch", () => {
  for (const name of [...Object.values(TimeEntryStatus), ...Object.values(ActivitySource), ...Object.values(ImportRowStatus)]) assert.ok(Object.hasOwn(nl, name), name)
})

test("every message of the server has its Dutch", () => {
  // Sentences in the C# code, except in comments, the log and errors that only we see.
  const ours = /^\s*(\/\/|\*|#)|\bLog\w*\(|\blog\w*\.|InvalidOperationException|InvalidDataException|AggregateException|ArgumentException|Console\.|description:|Forbid\(/i
  const found = ["../BL", "../DTO", "../Maentl"].flatMap((folder) =>
    files(folder, /\.cs$/, /[\\/](obj|bin|Migrations|Commands|DevSeeder\.cs|Program\.cs|KeyProtection\.cs|SafeXml\.cs|MicrosoftDay\.cs|MicrosoftIdentity\.cs)([\\/]|$)/).flatMap(({ path, text }) =>
      // A sentence over two lines is one.
      text.replace(/" \+\s*\$?"/g, "").split(/\r?\n/).flatMap((line) =>
        ours.test(line)
          ? []
          : [...line.matchAll(/\$?"((?:[^"\\]|\\.)*)"/g)].flatMap((m) => {
              let i = 0
              const sentence = m[1].replace(/\\"/g, '"').replace(/\{[^{}]+\}/g, () => `{${i++}}`)
              return /^[A-Z"{].* .*\.$/.test(sentence) ? [`${path}: ${sentence}`] : []
            }),
      ),
    ),
  )
  assert.ok(found.length > 100)
  assert.deepEqual([...new Set(found)].filter((f) => !Object.hasOwn(nlServer, f.slice(f.indexOf(": ") + 2))), [])
})

test("what the server filled in is put in the Dutch sentence", () => {
  assert.equal(toDutch("Client number 1001 already exists."), "Klantnummer 1001 bestaat al.")
  assert.equal(toDutch('Row 3: a client has at most 20 contacts; this one was skipped.'), "Rij 3: een klant heeft hooguit 20 contactpersonen; deze is overgeslagen.")
  assert.equal(toDutch("You booked this to Bakker (Zn.) $1 before (2x)"), "Je boekte dit eerder op Bakker (Zn.) $1 (2x)")
  assert.equal(toDutch("Something new."), "Something new.")
  assert.equal(toDutch("constructor"), "constructor")
})

test("a sentence made to be slow is not", () => {
  const start = performance.now()
  toDutch('Column "'.repeat(74))
  toDutch(`Row ${" has a cell of more than ".repeat(22)}`)
  toDutch('Column "'.repeat(100_000))
  assert.ok(performance.now() - start < 250)
})

test("outside a browser the texts are English", () => {
  assert.equal(tr("{0} of {1} shown", 3, 12), "3 of 12 shown")
  assert.equal(tr("{0}Record {1}", null, "x"), "Record x")
  assert.equal(reasonFromServer("KvK number 12345678; planned time, please check"), "KvK number 12345678; planned time, please check")
})

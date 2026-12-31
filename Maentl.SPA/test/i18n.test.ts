import assert from "node:assert/strict"
import { readdirSync, readFileSync } from "node:fs"
import { join } from "node:path"
import { test } from "node:test"
import ts from "typescript"
import { ActivitySource } from "../src/api/generated/model/activitySource.ts"
import { ImportRowStatus } from "../src/api/generated/model/importRowStatus.ts"
import { TimeEntryStatus } from "../src/api/generated/model/timeEntryStatus.ts"
import { rewriteCsv } from "../src/lib/csvText.ts"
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
  for (const [english, dutch] of [...Object.entries(nl), ...Object.entries(nlServer)]) {
    // The pattern itself is no help to anyone, so the Dutch leaves it out.
    if (!english.includes("regular expression")) assert.equal(holes(dutch), holes(english), english)
  }
})

test("nothing is shown on a page without going through the translation", () => {
  // Names, and examples to type, that are the same in both languages.
  const same = new Set(["Midiora", "Microsoft 365", "KvK", "signal", "Language / Taal", "Nederlands", "English", "NL123456789B01", "jansen.nl", "1001 Jansen", "IB-aangifte"])
  const visible = /^(title|placeholder|aria-label|label|description|alt|emptyLabel|valueLabel|note|first)$/
  const found: string[] = []
  for (const { path, text } of files("src", /\.tsx$/, /generated/)) {
    const source = ts.createSourceFile(path, text, ts.ScriptTarget.Latest, true, ts.ScriptKind.TSX)
    const report = (node: ts.Node, words: string) => {
      const clean = words.trim()
      if (/[A-Za-z]{2}/.test(clean) && !same.has(clean)) found.push(`${path}:${source.getLineAndCharacterOfPosition(node.getStart()).line + 1} ${clean}`)
    }
    // What an expression can put on the page. Not what goes into a call (tr has its own test) or is only compared.
    const shown = (node: ts.Node): void => {
      if (ts.isStringLiteralLike(node)) report(node, node.text)
      else if (ts.isTemplateExpression(node)) {
        report(node, node.head.text)
        for (const span of node.templateSpans) {
          report(span, span.literal.text)
          shown(span.expression)
        }
      } else if (ts.isConditionalExpression(node)) {
        shown(node.whenTrue)
        shown(node.whenFalse)
      } else if (ts.isBinaryExpression(node)) {
        if (/^(\|\||&&|\?\?|\+)$/.test(node.operatorToken.getText())) {
          shown(node.left)
          shown(node.right)
        }
      } else if (ts.isParenthesizedExpression(node) || ts.isJsxExpression(node)) {
        if (node.expression) shown(node.expression)
      }
    }
    const visit = (node: ts.Node): void => {
      if (ts.isJsxText(node)) report(node, node.text)
      else if (ts.isJsxExpression(node) && !ts.isJsxAttribute(node.parent)) shown(node)
      else if (ts.isJsxAttribute(node) && visible.test(node.name.getText()) && node.initializer) shown(node.initializer)
      ts.forEachChild(node, visit)
    }
    visit(source)
  }
  assert.deepEqual(found, [])
})

test("everything in the audit log has its Dutch", () => {
  const model = ["Domain.cs", "Tenancy.cs"].map((f) => readFileSync(join("../Maentl.SQL.Model", f), "utf8")).join("\n")
  const audited = model.split(/public (?=(?:abstract |static )?class )/).filter((c) => /^class (Tenant|AppUser)\b|IAuditLogged/.test(c.slice(0, c.indexOf("{"))))
  assert.ok(audited.length >= 12)
  const never = /^(SecretHash|Tokens|LastSeenAt|LastCodeStep|LastSignInOn|Tenant|Members)$/ // not in the log
  const fields = audited.flatMap((c) => [...c.matchAll(/public [\w<>?]+ (\w+) \{ get/g)].map((m) => m[1])).filter((f) => !never.test(f))
  // Written by hand in the server, not from a class.
  const written = ["../BL", "../Maentl"].flatMap((folder) =>
    files(folder, /\.cs$/, /[\\/](obj|bin)([\\/]|$)/).flatMap(({ text }) =>
      [...text.matchAll(/After = (?:System\.Text\.Json\.)?JsonSerializer\.Serialize\(new \{([^}]*)\}/g)].flatMap((m) => m[1].split(",").map((f) => (/^\s*(\w+) =/.exec(f) ?? /(\w+)\s*$/.exec(f))?.[1] ?? f)),
    ),
  )
  assert.ok(written.length > 10)
  const words = [...fields, ...written, "IncludeExported"].map((f) => f.replace(/([a-z])([A-Z])/g, "$1 $2"))
  assert.deepEqual([...new Set(words)].filter((w) => !Object.hasOwn(nl, w)), [])

  const text = readFileSync("src/lib/auditText.ts", "utf8")
  const types = audited.map((c) => /^class (\w+)/.exec(c)![1]).filter((t) => t !== "AppUser")
  assert.deepEqual(types.filter((t) => !text.includes(`  ${t}: tr(`)), [])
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

test("every heading of an exported file has its Dutch", () => {
  const headings = ["../BL/Work/TimeExportService.cs", "../BL/Audit/AuditService.cs"].flatMap((path) => {
    const list = /new Csv\(([^;]*)\);/.exec(readFileSync(path, "utf8"))
    assert.ok(list, path)
    return [...list[1].matchAll(/"([^"]+)"/g)].map((m) => m[1])
  })
  assert.equal(headings.length, 25)
  assert.deepEqual(headings.filter((h) => !Object.hasOwn(nl, h)), [])
})

test("an exported file is translated without touching anything else", () => {
  const file = '"date";"client";"billable";"description"\r\n"2026-12-31";"Jansen; ""Zn""";"yes";"\'=1+1"\r\n;;"no";"date\r\nyes"\r\n'
  const dutch = '"datum";"klant";"declarabel";"omschrijving"\r\n"2026-12-31";"Jansen; ""Zn""";"ja";"\'=1+1"\r\n;;"nee";"date\r\nyes"\r\n'
  assert.equal(rewriteCsv(file, (h) => nl[h], { billable: (v) => nl[v] }), dutch)
  assert.equal(rewriteCsv(file, (h) => h), file)
  assert.equal(rewriteCsv("not such a file", (h) => nl[h]), "not such a file")
  // As large as the server makes them, in good time.
  const start = performance.now()
  const line = `${Array.from({ length: 15 }, () => '"some text"').join(";")}\r\n`
  assert.equal(rewriteCsv(line.repeat(50_000), (h) => h).length, line.length * 50_000)
  assert.ok(performance.now() - start < 5_000)
})

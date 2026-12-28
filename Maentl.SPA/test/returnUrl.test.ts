import assert from "node:assert/strict"
import { test } from "node:test"
import { safeReturnUrl } from "../src/lib/returnUrl.ts"

const connect = "/connect/authorize?client_id=x&redirect_uri=http%3A%2F%2F127.0.0.1%3A5000%2F&scope=openid%20api&state=a_b-c~d"

for (const own of ["/", "/inbox", "/my-data", "/dossiers/01a238f2-2a75-753d-a63a-5feca62690d7", connect])
  test(`keeps ${own}`, () => assert.equal(safeReturnUrl(own), own))

const hostile = [
  null, "", "inbox", "https://evil.example", "//evil.example", "///evil.example", "/\\evil.example", "\\/evil.example",
  "/\t/evil.example", "/\n/evil.example", "/\r/evil.example", "\t//evil.example", " //evil.example", "/\0/evil.example",
  "/.//evil.example", "/x/..//evil.example", "/connect/..//evil.example", "/connect/\t/evil.example", "/%2e//evil.example",
  "javascript:alert(1)", "java\tscript:alert(1)", "data:text/html,x", "/\u2028/evil.example", "/\uff0f/evil.example",
]
for (const address of hostile) test(`refuses ${JSON.stringify(address)}`, () => assert.equal(safeReturnUrl(address), "/"))

// Whatever it lets through stays on our own site, for every character a browser may treat specially.
test("no single character opens the way out", () => {
  for (let code = 0; code < 0x3100; code++)
    for (const address of [`/${String.fromCharCode(code)}/evil.example`, `${String.fromCharCode(code)}//evil.example`, `/${String.fromCharCode(code)}evil.example`])
      assert.equal(new URL(safeReturnUrl(address), "https://midiora.example").origin, "https://midiora.example", `character ${code}`)
})

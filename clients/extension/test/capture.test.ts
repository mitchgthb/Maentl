import assert from "node:assert/strict"
import { test } from "node:test"
import { clean, looksLikeBsn, redactBsns } from "../src/core/redact.ts"
import { fromText, normalize } from "../src/core/signals.ts"
import { isBusinessSite, pageAddress } from "../src/core/sites.ts"
import { describe, emptyState, GAP_MS, MAX_BLOCK_MS, observe, OTHER_BROWSING, type PageInfo } from "../src/core/tracker.ts"

const DOMAINS = ["belastingdienst.nl", "exactonline.nl"]

test("BSNs are recognised by the elfproef and replaced", () => {
  assert.equal(looksLikeBsn("111222333"), true)
  assert.equal(looksLikeBsn("123456789"), false)
  assert.equal(redactBsns("Aangifte 1112 22 333 Jansen"), "Aangifte [bsn] Jansen")
  assert.equal(redactBsns("Order 123456789"), "Order 123456789")
})

test("clean drops query strings and BSNs and caps the length", () => {
  assert.equal(clean("See https://x.nl/a?token=abc#f for 111222333", 500), "See https://x.nl/a for [bsn]")
  assert.equal(clean("   ", 10), null)
  assert.equal(clean("abcdef", 3), "abc")
})

test("page addresses keep origin and path only, for web pages only", () => {
  assert.deepEqual(pageAddress("https://user:pw@www.Exactonline.nl/docs/111222333/view?x=1#top"), {
    host: "exactonline.nl",
    reference: "https://www.exactonline.nl/docs/[bsn]/view",
  })
  assert.equal(pageAddress("chrome://newtab/"), null)
  assert.equal(pageAddress("file:///C:/x.pdf"), null)
  assert.equal(pageAddress("not a url"), null)
})

test("business sites match the domain and its subdomains only", () => {
  assert.equal(isBusinessSite("mijn.belastingdienst.nl", DOMAINS), true)
  assert.equal(isBusinessSite("belastingdienst.nl", DOMAINS), true)
  assert.equal(isBusinessSite("nepbelastingdienst.nl", DOMAINS), false)
  assert.equal(isBusinessSite("belastingdienst.nl.evil.com", DOMAINS), false)
})

test("signals: labelled KvK, VAT, e-mail and non-free-mail domains, never a BSN", () => {
  const found = fromText("Mail van info@jansen.nl en piet@gmail.com, KvK 12345678, NL123456789B01, bsn 111222333")
  assert.deepEqual(normalize(found), ["kvk:12345678", "vat:NL123456789B01", "domain:jansen.nl", "email:info@jansen.nl", "email:piet@gmail.com"])
  assert.deepEqual(fromText("Factuur 12345678"), []) // bare 8 digits are not a KvK number
})

test("describe: business sites in detail, other sites without address, private windows not at all", () => {
  const business = describe({ url: "https://mijn.belastingdienst.nl/ib?id=7", title: "Aangifte IB - Jansen KvK 12345678", incognito: false }, DOMAINS)
  assert.deepEqual(business, {
    title: "Aangifte IB - Jansen KvK 12345678",
    reference: "https://mijn.belastingdienst.nl/ib",
    signals: ["kvk:12345678"],
  })
  assert.deepEqual(describe({ url: "https://news.example/story", title: "Private reading", incognito: false }, DOMAINS), {
    title: OTHER_BROWSING, reference: null, signals: [],
  })
  assert.equal(describe({ url: "https://mijn.belastingdienst.nl/", title: "x", incognito: true }, DOMAINS), null)
  assert.equal(describe(null, DOMAINS), null)
})

const page = (title: string): PageInfo => ({ title, reference: `https://exactonline.nl/${title}`, signals: [] })

test("tracker: one block per page, short visits dropped", () => {
  let { state, finished } = observe(emptyState(), page("a"), 0)
  assert.equal(finished.length, 0)
  ;({ state, finished } = observe(state, page("a"), 30_000)) // same page: continues
  assert.equal(finished.length, 0)
  ;({ state, finished } = observe(state, page("b"), 60_000)) // switch: a ends
  assert.deepEqual(finished.map((b) => [b.title, b.startedAt, b.endedAt]), [["a", 0, 60_000]])
  ;({ state, finished } = observe(state, page("c"), 61_000)) // b lasted 1 s: dropped
  assert.equal(finished.length, 0)
  ;({ state, finished } = observe(state, null, 90_000)) // focus lost: c ends
  assert.deepEqual(finished.map((b) => [b.title, b.endedAt]), [["c", 90_000]])
  assert.equal(state.current, null)
})

test("tracker: blocks are split at 30 minutes, and a sleeping browser does not count", () => {
  let { state } = observe(emptyState(), page("a"), 0)
  let finished
  for (let t = 60_000; t < MAX_BLOCK_MS; t += 60_000) ({ state } = observe(state, page("a"), t))
  ;({ state, finished } = observe(state, page("a"), MAX_BLOCK_MS))
  assert.deepEqual(finished.map((b) => b.endedAt - b.startedAt), [MAX_BLOCK_MS])
  assert.equal(state.current?.startedAt, MAX_BLOCK_MS)

  // Nothing heard for longer than the gap: the block ends where it was last seen.
  const lastSeen = state.current!.lastSeen
  ;({ state, finished } = observe(state, page("a"), lastSeen + GAP_MS + 10 * 60_000))
  assert.equal(finished.length, 0) // started at lastSeen: 0 s long
  assert.equal(state.current?.startedAt, lastSeen + GAP_MS + 10 * 60_000)
})

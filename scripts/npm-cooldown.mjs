#!/usr/bin/env node
// Cooldown gate for npm lockfiles: every package must have been public for at least 7 days.
//
// Most malicious releases are found and pulled within days, so new versions wait a week
// (Dependabot has the same cooldown). The one exception is a fix for a high or critical
// vulnerability: list it in scripts/cooldown-exceptions.json with the advisory, and this
// check confirms with GitHub's advisory database that the advisory is real, high or
// critical, for that package, and fixed by that version. Anything else fails.
//
// Usage (from a folder with package-lock.json):  node ../scripts/npm-cooldown.mjs [lockfile]
// No dependencies; Node 22+.

import { readFile } from "node:fs/promises"
import { dirname, join, resolve } from "node:path"
import { fileURLToPath } from "node:url"

const DAYS = Number(process.env.COOLDOWN_DAYS ?? 7)
const REGISTRY = "https://registry.npmjs.org/"
const EXCEPTIONS = join(dirname(fileURLToPath(import.meta.url)), "cooldown-exceptions.json")
const lockPath = resolve(process.argv[2] ?? "package-lock.json")
const now = Date.now()
const cutoff = now - DAYS * 24 * 60 * 60 * 1000

/** GET JSON with a timeout and a few retries (the registry occasionally drops a request). */
async function getJson(url, headers = {}) {
  for (let attempt = 1; ; attempt++) {
    try {
      const res = await fetch(url, { headers: { accept: "application/json", ...headers }, signal: AbortSignal.timeout(60_000) })
      if (res.ok) return await res.json()
      if (res.status === 404) return null
      throw new Error(`${res.status} ${res.statusText}`)
    } catch (err) {
      if (attempt >= 3) throw new Error(`${url}: ${err.message}`)
      await new Promise((r) => setTimeout(r, 1000 * attempt))
    }
  }
}

/** Plain x.y.z only; pre-releases never pass as a security fix. */
function parse(version) {
  const m = /^(\d+)\.(\d+)\.(\d+)$/.exec(version ?? "")
  return m ? m.slice(1).map(Number) : null
}
function compare(a, b) {
  for (let i = 0; i < 3; i++) if (a[i] !== b[i]) return a[i] - b[i]
  return 0
}

// Every registry package in the lockfile, once per name@version.
const lock = JSON.parse(await readFile(lockPath, "utf8"))
const wanted = new Map() // name -> Set(version)
for (const [path, entry] of Object.entries(lock.packages ?? {})) {
  if (!path || entry.link || !entry.resolved) continue
  if (!entry.resolved.startsWith(REGISTRY)) {
    console.error(`::error::${path}: not from the official registry (${entry.resolved})`)
    process.exitCode = 1
    continue
  }
  const name = entry.name ?? path.slice(path.lastIndexOf("node_modules/") + "node_modules/".length)
  if (!wanted.has(name)) wanted.set(name, new Set())
  wanted.get(name).add(entry.version)
}

// Publish dates, 16 requests at a time.
const published = new Map() // "name@version" -> ms
const names = [...wanted.keys()]
await Promise.all(
  Array.from({ length: 16 }, async () => {
    while (names.length) {
      const name = names.pop()
      const doc = await getJson(REGISTRY + name.replace("/", "%2F"))
      for (const version of wanted.get(name)) {
        const time = doc?.time?.[version]
        if (!time) throw new Error(`${name}@${version}: no publish date in the registry`)
        published.set(`${name}@${version}`, Date.parse(time))
      }
    }
  }),
)

const exceptions = JSON.parse(await readFile(EXCEPTIONS, "utf8")).exceptions ?? []
const advisories = new Map()
async function advisory(id) {
  if (!advisories.has(id)) {
    const headers = process.env.GITHUB_TOKEN ? { authorization: `Bearer ${process.env.GITHUB_TOKEN}` } : {}
    advisories.set(id, await getJson(`https://api.github.com/advisories/${encodeURIComponent(id)}`, headers))
  }
  return advisories.get(id)
}

/** Why an exception does not hold, or null when it does. */
async function refuse(name, version, exception) {
  if (!/^GHSA(-[23456789cfghjmpqrvwx]{4}){3}$/.test(exception.advisory ?? "")) return "advisory must be a GHSA id"
  const a = await advisory(exception.advisory)
  if (!a) return `${exception.advisory} not found`
  if (a.withdrawn_at) return `${exception.advisory} was withdrawn`
  if (!["high", "critical"].includes(a.severity)) return `${exception.advisory} is ${a.severity}, not high or critical`
  const v = parse(version)
  if (!v) return `${version} is not a plain release`
  const fixes = (a.vulnerabilities ?? []).some((vuln) => {
    const first = parse(vuln.first_patched_version)
    return vuln.package?.ecosystem === "npm" && vuln.package?.name === name && first && first[0] === v[0] && compare(v, first) >= 0
  })
  return fixes ? null : `${exception.advisory} is not fixed by ${name}@${version}`
}

let young = 0
for (const [key, at] of [...published].sort()) {
  const name = key.slice(0, key.lastIndexOf("@"))
  const version = key.slice(key.lastIndexOf("@") + 1)
  const exception = exceptions.find((e) => e.package === name && e.version === version)
  const days = ((now - at) / 86_400_000).toFixed(1)

  if (at <= cutoff) {
    if (exception) console.log(`::notice::${key} is now ${days} days old: its cooldown exception can be removed`)
    continue
  }
  young++
  if (!exception) {
    console.error(`::error::${key} was published ${days} days ago (cooldown ${DAYS} days)`)
    process.exitCode = 1
    continue
  }
  const why = await refuse(name, version, exception)
  if (why) {
    console.error(`::error::${key} (${days} days old): exception refused: ${why}`)
    process.exitCode = 1
  } else {
    console.log(`::warning::${key} is ${days} days old, allowed as the fix for ${exception.advisory} (${advisories.get(exception.advisory).severity})`)
  }
}

console.log(`${published.size} packages checked, ${young} younger than ${DAYS} days.`)

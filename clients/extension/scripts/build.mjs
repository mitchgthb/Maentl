// Builds the extension for Chrome/Edge and for Firefox from the same source:
//   dist/chrome   (load unpacked in chrome://extensions or edge://extensions)
//   dist/firefox  (load as temporary add-on in about:debugging)
// or into another folder: node scripts/build.mjs <folder> (the browser test does, so it leaves dist alone)
// Each script is bundled into one plain file (no modules, no minifying: store reviewers read it).
import { cp, mkdir, readFile, rm, writeFile } from "node:fs/promises"
import path from "node:path"
import { build } from "vite"

const root = path.resolve(import.meta.dirname, "..")
const dist = process.argv[2] ? path.resolve(process.argv[2]) : path.join(root, "dist")
const pkg = JSON.parse(await readFile(path.join(root, "package.json"), "utf8"))

const icons = Object.fromEntries([16, 32, 48, 128].map((size) => [size, `icons/${size}.png`])) // the logo, made from brand/midiora-icon-1024.png

const base = {
  manifest_version: 3,
  name: "Midiora",
  version: pkg.version,
  description: "__MSG_description__", // static/_locales, in the language of the browser and the store
  default_locale: "en",
  permissions: ["tabs", "idle", "storage", "alarms"],
  // The Midiora address is chosen when pairing; the extension asks for that one host only then.
  optional_host_permissions: ["https://*/*", "http://localhost/*", "http://127.0.0.1/*"],
  icons,
  action: { default_popup: "popup.html", default_title: "Midiora", default_icon: icons },
  incognito: "not_allowed",
  content_security_policy: { extension_pages: "script-src 'self'; object-src 'none'; base-uri 'none'" },
}

const targets = {
  chrome: { ...base, minimum_chrome_version: "116", background: { service_worker: "background.js" } },
  firefox: {
    ...base,
    background: { scripts: ["background.js"] },
    browser_specific_settings: {
      gecko: {
        // Replace with the firm's own add-on ID before publishing on addons.mozilla.org.
        id: "midiora-extension@maentl",
        strict_min_version: "128.0",
        data_collection_permissions: { required: ["browsingActivity"] },
      },
    },
  },
}

for (const [target, manifest] of Object.entries(targets)) {
  const outDir = path.join(dist, target)
  await rm(outDir, { recursive: true, force: true })
  await mkdir(outDir, { recursive: true })
  for (const entry of ["background", "popup"]) {
    await build({
      configFile: false,
      logLevel: "warn",
      root,
      build: {
        outDir,
        emptyOutDir: false,
        minify: false,
        target: "es2022",
        reportCompressedSize: false,
        lib: { entry: path.join(root, "src", `${entry}.ts`), formats: ["iife"], name: `midiora_${entry}`, fileName: () => `${entry}.js` },
      },
    })
  }
  await cp(path.join(root, "static"), outDir, { recursive: true })
  await writeFile(path.join(outDir, "manifest.json"), JSON.stringify(manifest, null, 2) + "\n")
  console.log(`built ${path.relative(root, outDir)}`)
}

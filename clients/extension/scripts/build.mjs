// Builds the extension for Chrome/Edge and for Firefox from the same source:
//   dist/chrome   (load unpacked in chrome://extensions or edge://extensions)
//   dist/firefox  (load as temporary add-on in about:debugging)
// Each script is bundled into one plain file (no modules, no minifying: store reviewers read it).
import { cp, mkdir, readFile, rm, writeFile } from "node:fs/promises"
import path from "node:path"
import { build } from "vite"

const root = path.resolve(import.meta.dirname, "..")
const pkg = JSON.parse(await readFile(path.join(root, "package.json"), "utf8"))

const base = {
  manifest_version: 3,
  name: "TaxFlow",
  version: pkg.version,
  description: "Records time on your firm's business sites for TaxFlow time suggestions. Private windows are never recorded.",
  permissions: ["tabs", "idle", "storage", "alarms"],
  // The TaxFlow address is chosen when pairing; the extension asks for that one host only then.
  optional_host_permissions: ["https://*/*", "http://localhost/*", "http://127.0.0.1/*"],
  action: { default_popup: "popup.html", default_title: "TaxFlow" },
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
        id: "taxflow-extension@maentl",
        strict_min_version: "128.0",
        data_collection_permissions: { required: ["browsingActivity"] },
      },
    },
  },
}

for (const [target, manifest] of Object.entries(targets)) {
  const outDir = path.join(root, "dist", target)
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
        lib: { entry: path.join(root, "src", `${entry}.ts`), formats: ["iife"], name: `taxflow_${entry}`, fileName: () => `${entry}.js` },
      },
    })
  }
  await cp(path.join(root, "static"), outDir, { recursive: true })
  await writeFile(path.join(outDir, "manifest.json"), JSON.stringify(manifest, null, 2) + "\n")
  console.log(`built dist/${target}`)
}

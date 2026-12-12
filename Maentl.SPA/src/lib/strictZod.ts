import { config } from "zod"

// Zod builds faster checks with `new Function` when it can. The security policy of the site refuses
// turning text into code, for zod too, so it does not try. Imported first: schemas read this when they are made.
config({ jitless: true })

import { defineConfig } from "orval"

// The web app's API layer is generated from the server's OpenAPI document, never written by hand:
//   npm run api:generate   (builds the API with -p:GenerateOpenApi=true, then runs Orval)
// CI regenerates both and fails if the committed files differ.
const input = {
  target: "./openapi/taxflow-api.json",
  // Session endpoints (/bff) are small and hand-written in src/services/authService.ts.
  filters: { mode: "exclude" as const, tags: ["Bff"] },
}

export default defineConfig({
  // Typed fetch functions + TanStack Query hooks, through our own fetcher (cookie, CSRF header, errors).
  client: {
    input,
    output: {
      mode: "tags-split",
      target: "src/api/generated/endpoints",
      schemas: "src/api/generated/model",
      client: "react-query",
      httpClient: "fetch",
      clean: true,
      override: {
        mutator: { path: "src/api/fetcher.ts", name: "apiFetch" },
      },
    },
  },
  // Zod schemas with the same rules as the server's validation attributes, for form feedback.
  zod: {
    input,
    output: {
      mode: "tags-split",
      target: "src/api/generated/zod",
      client: "zod",
      fileExtension: ".zod.ts",
      clean: true,
    },
  },
})

import type { QueryClient } from "@tanstack/react-query"
import { useGetMyData } from "@/api/generated/endpoints/my-data/my-data"

/** What TaxFlow keeps about me. Asks again the moment a pause runs out, so the page never shows a pause that is over. */
export const useMyData = (enabled = true) =>
  useGetMyData({
    query: {
      enabled,
      refetchInterval: (query) => {
        const until = query.state.data?.data.pause.until
        return until ? Math.max(1_000, Date.parse(until) - Date.now() + 1_000) : 5 * 60_000
      },
    },
  })

const about = ["/api/activities", "/api/my-data", "/api/suggestions"]

/** After a pause or a deletion: the activity itself, and the inbox that was made from it. */
export const refreshMyData = (queryClient: QueryClient) =>
  queryClient.invalidateQueries({ predicate: ({ queryKey: [path] }) => typeof path === "string" && about.includes(path) })

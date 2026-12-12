import type { QueryClient } from "@tanstack/react-query"

/** Loads every list and total of time again: one decision changes several of them, also the numbers in the menu. */
export const refreshTime = (queryClient: QueryClient) =>
  queryClient.invalidateQueries({ predicate: ({ queryKey: [path] }) => typeof path === "string" && path.startsWith("/api/time-entries") })

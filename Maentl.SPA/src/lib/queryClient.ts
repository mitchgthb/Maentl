import { MutationCache, QueryClient } from "@tanstack/react-query"

// One client for the whole app. Server data lives here, not in component state.
export const queryClient: QueryClient = new QueryClient({
  // Any change can finish a step of setting up the firm, and the number of open steps is always in the menu.
  mutationCache: new MutationCache({
    onSuccess: () => {
      void queryClient.invalidateQueries({ predicate: ({ queryKey: [path] }) => typeof path === "string" && path.startsWith("/api/setup") })
    },
  }),
  defaultOptions: {
    queries: {
      staleTime: 30_000,
      retry: 1,
      refetchOnWindowFocus: false,
    },
  },
})

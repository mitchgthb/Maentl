import { QueryClient } from "@tanstack/react-query"

// One client for the whole app. Server data lives here, not in component state.
export const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 30_000,
      retry: 1,
      refetchOnWindowFocus: false,
    },
  },
})

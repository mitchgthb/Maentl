import { useQuery } from "@tanstack/react-query"

/**
 * Shared shape for list hooks: loading/error/refetch on top of TanStack Query.
 * On failure the list is empty and the error is shown; no stand-in data.
 */
export function useApiList<T>(key: string, fetcher: () => Promise<T[]>) {
  const query = useQuery({ queryKey: [key], queryFn: fetcher })

  return {
    data: query.data ?? [],
    loading: query.isPending,
    error: query.error ? query.error.message : null,
    refetch: () => void query.refetch(),
  }
}

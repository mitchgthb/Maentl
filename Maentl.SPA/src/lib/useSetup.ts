import { useGetFirmSetup } from "@/api/generated/endpoints/setup/setup"
import { useAuth } from "@/context/AuthContext"
import { can } from "@/lib/roles"
import { firmSteps, type SetupStep } from "@/lib/setup"

/** The steps for the firm, for who may set it up. Asked again whenever a page that shows them opens. */
export const useFirmSteps = (): { allowed: boolean; steps?: SetupStep[]; loading: boolean; error: unknown } => {
  const { user } = useAuth()
  const allowed = can(user, "UsersManage") || can(user, "ServicesEdit")
  const query = useGetFirmSetup({ query: { enabled: allowed, staleTime: 0, refetchInterval: 5 * 60_000 } })
  return { allowed, steps: query.data ? firmSteps(query.data.data) : undefined, loading: allowed && query.isPending, error: query.error }
}

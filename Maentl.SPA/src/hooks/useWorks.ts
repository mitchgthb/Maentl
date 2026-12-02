import { getWorks } from "../services/api"
import { useApiList } from "./useApiList"

export type { Work } from "../utils/types"

export const useWorks = () => {
  const { data, ...rest } = useApiList("works", getWorks)
  return { works: data, ...rest }
}

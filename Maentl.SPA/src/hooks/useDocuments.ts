import { getDocuments } from "../services/api"
import { useApiList } from "./useApiList"

export type { Document } from "../utils/types"

export const useDocuments = () => {
  const { data, ...rest } = useApiList("documents", getDocuments)
  return { documents: data, ...rest }
}

import { getProjects } from "../services/api"
import { useApiList } from "./useApiList"

export type { Project } from "../utils/types"

export const useProjects = () => {
  const { data, ...rest } = useApiList("projects", getProjects)
  return { projects: data, ...rest }
}

import { getCustomers } from "../services/api"
import { useApiList } from "./useApiList"

export type { Customer } from "../utils/types"

export const useCustomers = () => {
  const { data, ...rest } = useApiList("customers", getCustomers)
  return { customers: data, ...rest }
}

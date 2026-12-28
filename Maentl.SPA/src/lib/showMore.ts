import { useState } from "react"

export interface ShownList<T> {
  /** The rows to draw. */
  visible: T[]
  total: number
  size: number
  more: () => void
  all: () => void
}

/**
 * The first rows of a long list; ShowMore under it adds the rest. Starts over when `resetOn` changes: another
 * day or filter is another list. Actions on "everything" must use `visible`, or name the total.
 */
export const useShowMore = <T>(rows: T[], resetOn = "", size = 25): ShownList<T> => {
  const [state, setState] = useState({ resetOn, count: size })
  const count = state.resetOn === resetOn ? state.count : size
  return {
    visible: rows.slice(0, count),
    total: rows.length,
    size,
    more: () => setState({ resetOn, count: count + size }),
    all: () => setState({ resetOn, count: Infinity }),
  }
}

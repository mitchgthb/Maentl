import type React from "react"
import { Button } from "@/components/ui/button"
import type { ShownList } from "@/lib/showMore"

/** Goes under a list from useShowMore. Draws nothing when every row is on the screen. */
export const ShowMore: React.FC<{
  list: ShownList<unknown>
  /** The most rows the server sends. At that number there may be more, so the list says it is not complete. */
  serverMax?: number
}> = ({ list, serverMax }) => {
  const left = list.total - list.visible.length
  const cut = serverMax !== undefined && list.total >= serverMax
  if (left === 0 && !cut) return null
  return (
    <div className="mt-3 flex flex-wrap items-center justify-center gap-2 text-sm text-muted-foreground">
      {left > 0 && (
        <>
          <span aria-live="polite">
            {list.visible.length} of {list.total} shown
          </span>
          <Button variant="outline" size="sm" onClick={list.more}>
            Show {Math.min(left, list.size)} more
          </Button>
          {left > list.size && (
            <Button variant="ghost" size="sm" onClick={list.all}>
              Show all
            </Button>
          )}
        </>
      )}
      {cut && <span>Only the first {serverMax} are listed here. Search or filter to find the others.</span>}
    </div>
  )
}

import type React from "react"
import { Button } from "@/components/ui/button"
import type { ShownList } from "@/lib/showMore"
import { tr } from "@/lib/i18n"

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
            {tr("{0} of {1} shown", list.visible.length, list.total)}
          </span>
          <Button variant="outline" size="sm" onClick={list.more}>
            {tr("Show {0} more", Math.min(left, list.size))}
          </Button>
          {left > list.size && (
            <Button variant="ghost" size="sm" onClick={list.all}>
              {tr("Show all")}
            </Button>
          )}
        </>
      )}
      {cut && <span>{tr("Only the first {0} are listed here. Search or filter to find the others.", serverMax)}</span>}
    </div>
  )
}

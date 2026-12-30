import type React from "react"
import { Circle, CircleCheck, Info } from "lucide-react"

/** Done, still to do, or nothing to tick. In words too, for who does not see the colour. */
const StepMark: React.FC<{ done?: boolean }> = ({ done }) => {
  const Icon = done === undefined ? Info : done ? CircleCheck : Circle
  return (
    <>
      <Icon aria-hidden className={`mt-0.5 h-5 w-5 shrink-0 ${done ? "text-green-600" : "text-gray-400"}`} />
      <span className="sr-only">{done === undefined ? "To read:" : done ? "Done:" : "To do:"}</span>
    </>
  )
}

export default StepMark

import type React from "react"
import { useState } from "react"
import { Link } from "react-router"
import { useGetMySetup } from "@/api/generated/endpoints/setup/setup"
import StepMark from "@/components/StepMark"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { useAuth } from "@/context/AuthContext"
import { firstDayDone, firstDaySteps } from "@/lib/setup"
import { tr } from "@/lib/i18n"

/** Hidden stays hidden in this browser only: the server does not need to know. Storage can be switched off. */
const hiddenKey = (userId: string) => `midiora.first-day-hidden.${userId}`
const isHidden = (userId: string) => {
  try {
    return window.localStorage.getItem(hiddenKey(userId)) === "1"
  } catch {
    return false
  }
}
const hide = (userId: string) => {
  try {
    window.localStorage.setItem(hiddenKey(userId), "1")
  } catch {
    // Then it is back after the page is opened again.
  }
}

/** What to do on a first day, above the inbox. Goes away by itself once someone captures and books their time. */
const FirstDay: React.FC = () => {
  const userId = useAuth().user?.id ?? ""
  const [hidden, setHidden] = useState(() => isHidden(userId))
  const mine = useGetMySetup({ query: { enabled: !hidden, staleTime: 0 } }).data?.data
  if (hidden || !mine || firstDayDone(mine)) return null

  return (
    <Card className="mb-6 max-w-3xl">
      <CardHeader className="pb-3">
        <div className="flex items-start justify-between gap-4">
          <CardTitle className="text-lg">{tr("Your first day")}</CardTitle>
          <Button
            size="sm"
            variant="ghost"
            onClick={() => {
              hide(userId)
              setHidden(true)
            }}
          >
            {tr("Hide")}
          </Button>
        </div>
        <CardDescription>{tr("A few steps, and Midiora keeps track of your work for you.")}</CardDescription>
      </CardHeader>
      <CardContent>
        <ol className="grid gap-3 text-sm">
          {firstDaySteps(mine).map((step) => (
            <li key={step.title} className="flex gap-3">
              <StepMark done={step.done} />
              <span>
                {step.path ? (
                  <Link to={step.path} className="font-medium underline">
                    {step.title}
                  </Link>
                ) : (
                  <span className="font-medium">{step.title}</span>
                )}
                <span className="block text-muted-foreground">{step.why}</span>
              </span>
            </li>
          ))}
        </ol>
      </CardContent>
    </Card>
  )
}

export default FirstDay

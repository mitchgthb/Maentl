import type React from "react"
import { Link } from "react-router"
import { Button } from "@/components/ui/button"
import { Card, CardContent } from "@/components/ui/card"
import { Badge, ErrorText, PageHeader } from "@/components/ui/field"
import StepMark from "@/components/StepMark"
import { useAuth } from "@/context/AuthContext"
import { errorMessage } from "@/lib/forms"
import { can } from "@/lib/roles"
import { stepsLeft } from "@/lib/setup"
import { useFirmSteps } from "@/lib/useSetup"
import { tr } from "@/lib/i18n"

/**
 * Everything a new firm has to do, in order. Each step is done on its own page; this one only shows how
 * far the firm is and who does what. A step ticks itself when it is really done (lib/setup.ts).
 */
const SetupView: React.FC = () => {
  const { user } = useAuth()
  const { steps, error } = useFirmSteps()
  const left = steps ? stepsLeft(steps) : 0
  // The first one this person can do now stands out.
  const next = steps?.find((step) => !step.optional && !step.done && can(user, step.needs))

  return (
    <div className="max-w-3xl">
      <PageHeader
        title={tr("Set up your firm")}
        description={
          !steps
            ? undefined
            : left === 0
              ? tr("Your firm is ready. What is left below is up to you.")
              : tr("{0} {1} to go before your firm can work. The optional ones can wait.", left, left === 1 ? tr("step") : tr("steps"))
        }
      />
      <ErrorText>{error ? errorMessage(error) : null}</ErrorText>
      <ol className="grid gap-3">
        {steps?.map((step) => (
          <li key={step.title}>
            <Card className={step === next ? "border-blue-500" : undefined}>
              <CardContent className="flex flex-wrap items-start gap-4 p-4">
                <StepMark done={step.done} />
                <div className="min-w-0 flex-1 basis-64">
                  <h2 className="flex flex-wrap items-center gap-2 font-sans font-semibold">
                    {step.title}
                    {step.optional && <Badge>{tr("optional")}</Badge>}
                  </h2>
                  <p className="text-sm text-muted-foreground">{step.why}</p>
                  {step.now && <p className="mt-1 text-sm">{tr("Now: {0}", step.now)}</p>}
                </div>
                {can(user, step.needs) ? (
                  <Button asChild size="sm" variant={step === next ? "default" : "outline"}>
                    <Link to={step.path}>{step.action}</Link>
                  </Button>
                ) : (
                  !step.done && <span className="self-center text-sm text-muted-foreground">{tr("{0} does this", step.who)}</span>
                )}
              </CardContent>
            </Card>
          </li>
        ))}
      </ol>
    </div>
  )
}

export default SetupView

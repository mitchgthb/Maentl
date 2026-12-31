import { useEffect, useRef, useState, type FormEvent } from "react"
import { Loader2 } from "lucide-react"
import { KeyIcon } from "@/components/icons"
import { Button } from "@/components/ui/button"
import { ErrorText } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { useAuth } from "@/context/AuthContext"
import { constrain, rules } from "@/lib/inputRules"
import { passkeysSupported } from "@/lib/passkeys"
import { onStepUp } from "@/lib/stepUp"
import { stepUpWithCode, stepUpWithPasskey } from "@/services/authService"
import { tr } from "@/lib/i18n"

/** Asks for the second factor again before a sensitive action. Opens by itself when the API wants it. */
const StepUpDialog: React.FC = () => {
  const { user } = useAuth()
  const dialog = useRef<HTMLDialogElement>(null)
  const answer = useRef<((confirmed: boolean) => void) | null>(null)
  const [code, setCode] = useState("")
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const finish = (confirmed: boolean) => {
    answer.current?.(confirmed)
    answer.current = null
    setCode("")
    setError(null)
    dialog.current?.close()
  }

  useEffect(() => {
    const stop = onStepUp(
      () =>
        new Promise<boolean>((resolve) => {
          answer.current = resolve
          dialog.current?.showModal()
        }),
    )
    return () => {
      stop()
      answer.current?.(false)
    }
  }, [])

  const confirm = async (proof: () => Promise<void>) => {
    setBusy(true)
    setError(null)
    try {
      await proof()
      finish(true)
    } catch (e) {
      setCode("")
      setError(e instanceof Error ? e.message : tr("That did not work. Try again."))
    } finally {
      setBusy(false)
    }
  }

  const submit = (e: FormEvent) => {
    e.preventDefault()
    void confirm(() => stepUpWithCode(code))
  }

  return (
    <dialog
      ref={dialog}
      aria-labelledby="step-up-title"
      onClose={() => finish(false)}
      className="m-auto w-full max-w-sm rounded-lg border bg-background p-6 text-foreground shadow-lg backdrop:bg-black/40"
    >
      <form onSubmit={submit} className="space-y-4">
        <div>
          <h2 id="step-up-title" className="text-lg font-semibold">
            {tr("Confirm it is you")}
          </h2>
          <p className="text-sm text-muted-foreground">{tr("This change needs a fresh check. It then counts for 5 minutes.")}</p>
        </div>
        <label className="block space-y-1 text-sm font-medium">
          <span>{tr("Code from your authenticator app")}</span>
          <Input
            autoFocus
            autoComplete="one-time-code"
            {...constrain({ value: code, onChange: (e) => setCode(e.target.value) }, rules.digits(6))}
          />
        </label>
        <ErrorText>{error}</ErrorText>
        <div className="flex flex-wrap justify-end gap-2">
          {user?.hasPasskey && passkeysSupported() && (
            <Button type="button" variant="outline" className="mr-auto" disabled={busy} onClick={() => confirm(stepUpWithPasskey)}>
              <KeyIcon /> {tr("Use a passkey")}
            </Button>
          )}
          <Button type="button" variant="ghost" onClick={() => finish(false)}>
            {tr("Cancel")}
          </Button>
          <Button type="submit" disabled={busy || code.length !== 6}>
            {busy && <Loader2 className="animate-spin" />} {tr("Confirm")}
          </Button>
        </div>
      </form>
    </dialog>
  )
}

export default StepUpDialog

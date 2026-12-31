import type React from "react"
import { useState } from "react"
import { Navigate, useNavigate, useSearchParams } from "react-router"
import WelcomePage from "@/components/WelcomePage"
import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"
import { Alert, AlertDescription } from "@/components/ui/alert"
import { Loader2 } from "lucide-react"
import { KeyIcon } from "@/components/icons"
import { useAuth } from "../context/AuthContext"
import { constrain, rules } from "@/lib/inputRules"
import { passkeysSupported } from "@/lib/passkeys"
import { safeReturnUrl } from "@/lib/returnUrl"
import {
  login,
  loginWithMfaCode,
  loginWithPasskey,
  loginWithRecoveryCode,
  type LoginStatus,
} from "../services/authService"
import { tr } from "@/lib/i18n"

type Step = "password" | "code" | "recovery"

const LoginView: React.FC = () => {
  const { isFullySignedIn, isAuthenticated, refresh } = useAuth()
  const navigate = useNavigate()
  const [params] = useSearchParams()
  const returnUrl = safeReturnUrl(params.get("returnUrl"))

  const [step, setStep] = useState<Step>("password")
  const [email, setEmail] = useState("")
  const [password, setPassword] = useState("")
  const [code, setCode] = useState("")
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  if (isFullySignedIn) return <Navigate to={returnUrl} replace />
  if (isAuthenticated && step === "password") return <Navigate to="/mfa-setup" replace />

  const finish = async (status: LoginStatus) => {
    if (status === "mfa_required") {
      setStep("code")
      return
    }
    await refresh()
    if (status === "mfa_enrollment_required") {
      navigate("/mfa-setup", { replace: true })
    } else {
      navigate(returnUrl, { replace: true })
    }
  }

  const submit = async (e: React.FormEvent) => {
    e.preventDefault()
    setBusy(true)
    setError(null)
    try {
      if (step === "password") await finish(await login(email, password))
      else if (step === "code") await finish(await loginWithMfaCode(code))
      else await finish(await loginWithRecoveryCode(code))
    } catch (err) {
      setError(err instanceof Error ? err.message : tr("Sign-in failed."))
    } finally {
      setPassword("")
      setCode("")
      setBusy(false)
    }
  }

  const withPasskey = async () => {
    setBusy(true)
    setError(null)
    try {
      await finish(await loginWithPasskey())
    } catch (err) {
      setError(err instanceof Error ? err.message : tr("Sign-in failed."))
    } finally {
      setBusy(false)
    }
  }

  return (
    <WelcomePage
      title={tr("Sign in to Midiora")}
      description={
        step === "password"
          ? tr("Use your work email and password.")
          : step === "code"
            ? tr("Enter the 6-digit code from your authenticator app. Each code works once.")
            : tr("Enter one of your recovery codes.")
      }
    >
      <form onSubmit={submit} className="space-y-4">
        {error && (
          <Alert variant="destructive">
            <AlertDescription>{error}</AlertDescription>
          </Alert>
        )}

        {step === "password" ? (
          <>
            <label className="block space-y-1 text-sm font-medium">
              <span>{tr("Email")}</span>
              <Input
                type="email"
                autoComplete="username"
                required
                {...constrain({ value: email, onChange: (e) => setEmail(e.target.value) }, rules.email())}
              />
            </label>
            <label className="block space-y-1 text-sm font-medium">
              <span>{tr("Password")}</span>
              <Input
                type="password"
                autoComplete="current-password"
                required
                {...constrain({ value: password, onChange: (e) => setPassword(e.target.value) }, rules.password())}
              />
            </label>
          </>
        ) : (
          <label className="block space-y-1 text-sm font-medium">
            <span>{step === "code" ? tr("Authentication code") : tr("Recovery code")}</span>
            <Input
              autoComplete="one-time-code"
              required
              autoFocus
              {...constrain(
                { value: code, onChange: (e) => setCode(e.target.value) },
                step === "code" ? rules.digits(6) : rules.code(16),
              )}
            />
          </label>
        )}

        <Button type="submit" disabled={busy} className="w-full" size="lg">
          {busy && <Loader2 className="mr-2 h-4 w-4 animate-spin" />}
          {step === "password" ? tr("Continue") : tr("Verify")}
        </Button>

        {step === "password" && passkeysSupported() && (
          <Button type="button" variant="outline" size="lg" className="w-full" disabled={busy} onClick={withPasskey}>
            <KeyIcon /> {tr("Sign in with a passkey")}
          </Button>
        )}

        {step === "code" && (
          <button type="button" className="w-full text-sm text-muted-foreground underline" onClick={() => setStep("recovery")}>
            {tr("Lost your phone? Use a recovery code")}
          </button>
        )}
      </form>
    </WelcomePage>
  )
}

export default LoginView

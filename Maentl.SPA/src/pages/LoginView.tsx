import type React from "react"
import { useState } from "react"
import { Navigate, useNavigate, useSearchParams } from "react-router"
import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { Alert, AlertDescription } from "@/components/ui/alert"
import { KeyRound, Loader2, Shield } from "lucide-react"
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
    } else if (returnUrl.startsWith("/connect/")) {
      // Desktop app / extension sign-in: continue on the server.
      window.location.assign(returnUrl)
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
      setError(err instanceof Error ? err.message : "Sign-in failed.")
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
      setError(err instanceof Error ? err.message : "Sign-in failed.")
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="min-h-screen flex items-center justify-center bg-gray-50 p-4">
      <Card className="w-full max-w-md">
        <CardHeader className="text-center">
          <div className="mx-auto mb-4 flex h-12 w-12 items-center justify-center rounded-full bg-blue-100">
            <Shield className="h-6 w-6 text-blue-600" />
          </div>
          <CardTitle className="text-2xl font-bold">Sign in to Midiora</CardTitle>
          <CardDescription>
            {step === "password" && "Use your work email and password."}
            {step === "code" && "Enter the 6-digit code from your authenticator app. Each code works once."}
            {step === "recovery" && "Enter one of your recovery codes."}
          </CardDescription>
        </CardHeader>
        <CardContent>
          <form onSubmit={submit} className="space-y-4">
            {error && (
              <Alert variant="destructive">
                <AlertDescription>{error}</AlertDescription>
              </Alert>
            )}

            {step === "password" ? (
              <>
                <label className="block space-y-1 text-sm font-medium">
                  <span>Email</span>
                  <Input
                    type="email"
                    autoComplete="username"
                    required
                    {...constrain({ value: email, onChange: (e) => setEmail(e.target.value) }, rules.email())}
                  />
                </label>
                <label className="block space-y-1 text-sm font-medium">
                  <span>Password</span>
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
                <span>{step === "code" ? "Authentication code" : "Recovery code"}</span>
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
              {step === "password" ? "Continue" : "Verify"}
            </Button>

            {step === "password" && passkeysSupported() && (
              <Button type="button" variant="outline" size="lg" className="w-full" disabled={busy} onClick={withPasskey}>
                <KeyRound /> Sign in with a passkey
              </Button>
            )}

            {step === "code" && (
              <button type="button" className="w-full text-sm text-muted-foreground underline" onClick={() => setStep("recovery")}>
                Lost your phone? Use a recovery code
              </button>
            )}
          </form>
        </CardContent>
      </Card>
    </div>
  )
}

export default LoginView

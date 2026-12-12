import type React from "react"
import { useState } from "react"
import { Navigate, useNavigate } from "react-router"
import { useQuery } from "@tanstack/react-query"
import { Button } from "@/components/ui/button"
import { Input } from "@/components/ui/input"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { Alert, AlertDescription } from "@/components/ui/alert"
import { Check, Copy, Loader2, ShieldCheck } from "lucide-react"
import { QRCodeSVG } from "qrcode.react"
import { CodeText } from "@/components/ui/code-text"
import { useAuth } from "../context/AuthContext"
import { enableMfa, getMfaSetup } from "../services/authService"
import { constrain, rules } from "@/lib/inputRules"

// MFA is mandatory: a password-only session can reach this page and nothing else.
const MfaSetupView: React.FC = () => {
  const { isAuthenticated, isFullySignedIn, loading, refresh } = useAuth()
  const navigate = useNavigate()
  const [code, setCode] = useState("")
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [recoveryCodes, setRecoveryCodes] = useState<string[] | null>(null)

  const setup = useQuery({
    queryKey: ["mfa-setup"],
    queryFn: getMfaSetup,
    enabled: isAuthenticated && !isFullySignedIn,
    retry: false,
    staleTime: Infinity,
  })

  if (loading) return null
  if (!isAuthenticated) return <Navigate to="/login" replace />
  if (isFullySignedIn && !recoveryCodes) return <Navigate to="/" replace />

  const submit = async (e: React.FormEvent) => {
    e.preventDefault()
    setBusy(true)
    setError(null)
    try {
      setRecoveryCodes(await enableMfa(code))
    } catch (err) {
      setError(err instanceof Error ? err.message : "Could not verify the code.")
    } finally {
      setCode("")
      setBusy(false)
    }
  }

  const done = async () => {
    await refresh()
    navigate("/", { replace: true })
  }

  // Shown once: the server stores only hashes of these codes.
  if (recoveryCodes) {
    return (
      <Page title="Save your recovery codes" description="Each code works once if you lose your phone. They are shown only now.">
        <ul className="grid grid-cols-2 gap-2 rounded-md border bg-gray-50 p-4 font-mono text-sm">
          {recoveryCodes.map((c) => (
            <li key={c}>
              <CodeText value={c} group={c.length} className="text-sm" />
            </li>
          ))}
        </ul>
        {/* One per line, ready to paste into a password manager. */}
        <CopyButton text={recoveryCodes.join("\n")} label="Copy all codes" className="w-full" />
        <Button className="w-full" onClick={done}>
          I have saved them
        </Button>
      </Page>
    )
  }

  return (
    <Page title="Set up two-step sign-in" description="TaxFlow requires an authenticator app (Microsoft Authenticator, Google Authenticator or similar).">
      {setup.isPending && <Loader2 className="mx-auto h-6 w-6 animate-spin" />}
      {setup.error && (
        <Alert variant="destructive">
          <AlertDescription>{setup.error.message}</AlertDescription>
        </Alert>
      )}
      {setup.data && (
        <form onSubmit={submit} className="space-y-4">
          <ol className="list-decimal space-y-2 pl-5 text-sm">
            <li>
              In your authenticator app, add an account and scan this code:
              <div className="mt-2 flex justify-center">
                {/* Drawn in the browser: the secret never goes to another service. */}
                <QRCodeSVG
                  value={setup.data.authenticatorUri}
                  size={192}
                  level="M"
                  marginSize={4}
                  title="QR code for your authenticator app"
                  className="rounded border bg-white"
                />
              </div>
            </li>
            <li>
              Can't scan? Enter this key instead:
              <span className="mt-1 flex items-center gap-2">
                <span className="block flex-1 break-all rounded bg-gray-100 p-2">
                  <CodeText value={setup.data.sharedKey} />
                </span>
                <CopyButton text={setup.data.sharedKey} size="sm" />
              </span>
              <span className="mt-1 block text-xs text-muted-foreground">
                The key has only letters A–Z and the digits 2–7 (shown in{" "}
                <span className="font-semibold text-blue-700 underline decoration-dotted">blue</span>). It never
                contains a zero or a one, so every round character is the letter O. Settings: time-based (TOTP),
                SHA-1, 6 digits, 30 seconds.
              </span>
            </li>
            <li>Type the 6-digit code the app shows.</li>
          </ol>
          {error && (
            <Alert variant="destructive">
              <AlertDescription>{error}</AlertDescription>
            </Alert>
          )}
          <Input
            autoComplete="one-time-code"
            required
            placeholder="123456"
            {...constrain({ value: code, onChange: (e) => setCode(e.target.value) }, rules.digits(6))}
          />
          <Button type="submit" disabled={busy} className="w-full">
            {busy && <Loader2 className="mr-2 h-4 w-4 animate-spin" />}
            Turn on two-step sign-in
          </Button>
        </form>
      )}
    </Page>
  )
}

const CopyButton: React.FC<{ text: string; label?: string; size?: "sm"; className?: string }> = ({
  text,
  label = "Copy",
  size,
  className,
}) => {
  const [state, setState] = useState<"idle" | "copied" | "failed">("idle")
  const copy = async () => {
    try {
      await navigator.clipboard.writeText(text)
      setState("copied")
    } catch {
      setState("failed") // the browser refused access to the clipboard
    }
  }
  return (
    <Button type="button" variant="outline" size={size} className={className} onClick={copy}>
      {state === "copied" ? <Check /> : <Copy />}
      <span aria-live="polite">{state === "copied" ? "Copied" : state === "failed" ? "Select and copy by hand" : label}</span>
    </Button>
  )
}

const Page: React.FC<{ title: string; description: string; children: React.ReactNode }> = ({ title, description, children }) => (
  <div className="min-h-screen flex items-center justify-center bg-gray-50 p-4">
    <Card className="w-full max-w-md">
      <CardHeader className="text-center">
        <div className="mx-auto mb-4 flex h-12 w-12 items-center justify-center rounded-full bg-green-100">
          <ShieldCheck className="h-6 w-6 text-green-700" />
        </div>
        <CardTitle className="text-2xl font-bold">{title}</CardTitle>
        <CardDescription>{description}</CardDescription>
      </CardHeader>
      <CardContent className="space-y-4">{children}</CardContent>
    </Card>
  </div>
)

export default MfaSetupView

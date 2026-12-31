import type React from "react"
import { useEffect, useState } from "react"
import { useNavigate } from "react-router"
import { Loader2 } from "lucide-react"
import WelcomePage from "@/components/WelcomePage"
import { Button } from "@/components/ui/button"
import { ErrorText } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { useAuth } from "@/context/AuthContext"
import { constrain, rules } from "@/lib/inputRules"
import { readInvitation } from "@/lib/invitation"
import { acceptInvitation } from "@/services/authService"
import { tr } from "@/lib/i18n"

/** Opened from the invitation link: the person chooses a password, and sets up MFA next. */
const InvitationView: React.FC = () => {
  const { isAuthenticated, loading, refresh } = useAuth()
  const navigate = useNavigate()
  const [invitation] = useState(() => readInvitation(window.location.hash))
  const [password, setPassword] = useState("")
  const [again, setAgain] = useState("")
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  // The link is a key: take it out of the address bar and the browser history.
  useEffect(() => window.history.replaceState(window.history.state, "", "/invitation"), [])

  if (loading) return null

  const submit = async (e: React.FormEvent) => {
    e.preventDefault()
    if (!invitation) return
    if (password.length < 12) return setError(tr("Use at least 12 characters. A few words together work well."))
    if (password !== again) return setError(tr("The two passwords are not the same."))
    setBusy(true)
    setError(null)
    try {
      await acceptInvitation(invitation.userId, invitation.token, password)
      await refresh()
      navigate("/mfa-setup", { replace: true })
    } catch (err) {
      setError(err instanceof Error ? err.message : tr("That did not work. Try again."))
      setBusy(false)
    }
  }

  const problem = !invitation
    ? tr("This link is not complete. Open the whole link you received, or ask your firm's admin for a new one.")
    : isAuthenticated && !busy
      ? tr("Someone is signed in in this browser. Sign out first, then open the link again.")
      : null

  return (
    <WelcomePage
      title={tr("Welcome to Midiora")}
      description={tr("Choose a password of at least 12 characters that is hard to guess: a few words that have nothing to do with each other work well. Next you connect an authenticator app.")}
    >
      {problem ? (
        <ErrorText>{problem}</ErrorText>
      ) : (
        <form onSubmit={submit} className="space-y-4">
          <label className="block space-y-1 text-sm font-medium">
            <span>{tr("Password")}</span>
            <Input
              type="password"
              autoComplete="new-password"
              autoFocus
              required
              {...constrain({ value: password, onChange: (e) => setPassword(e.target.value) }, rules.password())}
            />
          </label>
          <label className="block space-y-1 text-sm font-medium">
            <span>{tr("Same password again")}</span>
            <Input
              type="password"
              autoComplete="new-password"
              required
              {...constrain({ value: again, onChange: (e) => setAgain(e.target.value) }, rules.password())}
            />
          </label>
          <ErrorText>{error}</ErrorText>
          <Button type="submit" className="w-full" disabled={busy}>
            {busy && <Loader2 className="animate-spin" />} {tr("Continue")}
          </Button>
        </form>
      )}
    </WelcomePage>
  )
}

export default InvitationView

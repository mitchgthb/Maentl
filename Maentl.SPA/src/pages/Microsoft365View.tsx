import type React from "react"
import { useEffect, useRef, useState } from "react"
import { Link, useNavigate } from "react-router"
import { Loader2 } from "lucide-react"
import { useCompleteMyMicrosoft365 } from "@/api/generated/endpoints/microsoft365/microsoft365"
import { ErrorText, PageHeader } from "@/components/ui/field"
import { errorMessage } from "@/lib/forms"
import { readAnswer } from "@/lib/microsoft365"
import { tr } from "@/lib/i18n"

/** Where Microsoft sends someone back after signing in there. */
const Microsoft365View: React.FC = () => {
  const navigate = useNavigate()
  const [answer] = useState(() => readAnswer(window.location.hash))
  const complete = useCompleteMyMicrosoft365({ mutation: { onSuccess: () => navigate("/account/data", { replace: true }) } })
  const { mutate } = complete
  const sent = useRef(false)

  useEffect(() => {
    // The code works once: send it once, and take it out of the address bar and the history.
    window.history.replaceState(window.history.state, "", "/microsoft365")
    if (sent.current || !answer || answer === "refused") return
    sent.current = true
    mutate({ data: answer })
  }, [answer, mutate])

  const problem =
    answer === "refused"
      ? tr("Nothing was connected. You stopped at Microsoft, or your firm's IT has not approved Midiora yet.")
      : !answer
        ? tr("There is nothing to finish here.")
        : complete.error
          ? errorMessage(complete.error)
          : null

  return (
    <div className="max-w-2xl">
      <PageHeader title="Microsoft 365" />
      {problem ? (
        <>
          <ErrorText>{problem}</ErrorText>
          <Link className="mt-4 inline-block text-sm underline" to="/account/data">
            {tr("Back to My data")}
          </Link>
        </>
      ) : (
        <p className="flex items-center gap-2 text-sm">
          <Loader2 className="h-4 w-4 animate-spin" /> {tr("Connecting…")}
        </p>
      )}
    </div>
  )
}

/** For the firm's IT, who may have no account in Midiora: says only what Microsoft answered, and does nothing with it. */
export const Microsoft365ApprovedView: React.FC = () => {
  const [refused] = useState(() => new URLSearchParams(window.location.search).has("error"))
  useEffect(() => window.history.replaceState(window.history.state, "", "/microsoft365/approved"), [])
  return (
    <main className="mx-auto max-w-xl p-10">
      <h1 className="mb-2 text-2xl font-bold">{tr("Midiora and Microsoft 365")}</h1>
      <p>
        {refused
          ? tr("Midiora was not approved, and nothing changed. Open the link again to try once more.")
          : tr("Thank you, you are done here and can close this page. People in your firm can now connect their own account in Midiora.")}
      </p>
    </main>
  )
}

export default Microsoft365View

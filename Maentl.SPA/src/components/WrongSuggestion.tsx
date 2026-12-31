import { useRef, useState } from "react"
import { FlagIcon } from "@/components/icons"
import { apiFetch } from "@/api/fetcher"
import { Button } from "@/components/ui/button"
import { ErrorText } from "@/components/ui/field"
import { useAuth } from "@/context/AuthContext"
import { errorMessage } from "@/lib/forms"
import { tr } from "@/lib/i18n"

const reasons = {
  WrongClient: tr("Wrong client"),
  WrongDossier: tr("Right client, wrong dossier"),
  WrongTime: tr("The time is wrong"),
  ShouldBeSplit: tr("This is more than one piece of work"),
  NotWork: tr("This is not work"),
  SomethingElse: tr("Something else"),
}
const sources = { Desktop: tr("Programs on your computer"), Browser: tr("Websites"), Mail: tr("Sent mail"), Calendar: tr("Calendar"), Other: tr("Other") }

/**
 * "This is wrong", for the pilot: sends a reason and the source, nothing else, and shows that first. Only there when the
 * server has it switched on (Maentl/Features/WrongSuggestions.cs, which also says how to take it out).
 */
const WrongSuggestion: React.FC<{ id: string }> = ({ id }) => {
  const { user } = useAuth()
  const dialog = useRef<HTMLDialogElement>(null)
  const [source, setSource] = useState<keyof typeof sources | null>(null)
  const [reason, setReason] = useState<keyof typeof reasons | null>(null)
  const [state, setState] = useState<"asking" | "sending" | "sent">("asking")
  const [error, setError] = useState<string | null>(null)

  if (!user?.features.includes("WrongSuggestion")) return null
  if (state === "sent") return <span className="px-3 text-sm text-muted-foreground">{tr("Sent, thank you")}</span>

  const url = `/api/wrong-suggestions/${id}`
  const open = async () => {
    setReason(null)
    setSource(null)
    setError(null)
    dialog.current?.showModal()
    try {
      setSource((await apiFetch<{ data: { source: keyof typeof sources } }>(url)).data.source)
    } catch (e) {
      setError(errorMessage(e))
    }
  }
  const send = async () => {
    setState("sending")
    setError(null)
    try {
      await apiFetch(url, { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ reason }) })
      dialog.current?.close()
      setState("sent")
    } catch (e) {
      setError(errorMessage(e))
      setState("asking")
    }
  }

  return (
    <>
      <Button size="sm" variant="ghost" onClick={() => void open()}>
        <FlagIcon /> {tr("This is wrong")}
      </Button>
      <dialog
        ref={dialog}
        aria-labelledby={`wrong-${id}`}
        className="m-auto w-full max-w-md rounded-lg border bg-background p-6 text-foreground shadow-lg backdrop:bg-black/40"
      >
        <form
          className="space-y-4"
          onSubmit={(e) => {
            e.preventDefault()
            void send()
          }}
        >
          <h2 id={`wrong-${id}`} className="text-lg font-semibold">
            {tr("What is wrong with this suggestion?")}
          </h2>
          <div className="grid gap-2 text-sm">
            {Object.entries(reasons).map(([value, label]) => (
              <label key={value} className="flex items-center gap-2">
                <input type="radio" name={`reason-${id}`} checked={reason === value} onChange={() => setReason(value as keyof typeof reasons)} />
                {label}
              </label>
            ))}
          </div>
          <div className="rounded-md bg-gray-50 p-3 text-sm">
            <p className="font-medium">{tr("This is all that is sent to the makers of Midiora:")}</p>
            <p>{tr("Reason: {0}", reason ? reasons[reason] : tr("pick one above"))}</p>
            <p>{tr("Where it came from: {0}", source ? sources[source] : "…")}</p>
            <p className="mt-2 text-muted-foreground">{tr("Not your name, your firm, the client, a title or the time. The suggestion stays here, for you to correct.")}</p>
          </div>
          <ErrorText>{error}</ErrorText>
          <div className="flex justify-end gap-2">
            <Button type="button" variant="ghost" onClick={() => dialog.current?.close()}>
              {tr("Cancel")}
            </Button>
            <Button type="submit" disabled={!reason || !source || state === "sending"}>
              {tr("Send")}
            </Button>
          </div>
        </form>
      </dialog>
    </>
  )
}

export default WrongSuggestion

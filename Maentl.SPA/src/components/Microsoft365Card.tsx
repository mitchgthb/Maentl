import type React from "react"
import { useState } from "react"
import { useQueryClient } from "@tanstack/react-query"
import {
  getGetMyMicrosoft365QueryKey,
  useCheckMyMicrosoft365,
  useDisconnectMyMicrosoft365,
  useGetMyMicrosoft365,
  useStartMyMicrosoft365,
} from "@/api/generated/endpoints/microsoft365/microsoft365"
import { MicrosoftStatus } from "@/api/generated/model"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { ErrorText } from "@/components/ui/field"
import { errorMessage, formatTime } from "@/lib/forms"
import { goToMicrosoft } from "@/lib/microsoft365"
import { tr } from "@/lib/i18n"

/** My own connection with Microsoft 365. Not shown while the firm has it off. */
const Microsoft365Card: React.FC = () => {
  const queryClient = useQueryClient()
  const [checked, setChecked] = useState(false)
  const query = useGetMyMicrosoft365()
  const refresh = () => queryClient.invalidateQueries({ queryKey: getGetMyMicrosoft365QueryKey() })
  const start = useStartMyMicrosoft365({ mutation: { onSuccess: (r) => goToMicrosoft(r.data.url) } })
  const check = useCheckMyMicrosoft365({ mutation: { onSuccess: () => (setChecked(true), refresh()) } })
  const disconnect = useDisconnectMyMicrosoft365({ mutation: { onSuccess: () => (setChecked(false), refresh()) } })

  const mine = query.data?.data
  if (!mine || mine.status === MicrosoftStatus.Off) return null
  const connected = mine.status === MicrosoftStatus.Connected
  const again = mine.status === MicrosoftStatus.ReconnectNeeded
  const busy = start.isPending || start.isSuccess || check.isPending || disconnect.isPending
  const error = start.error ?? check.error ?? disconnect.error

  const stop = () => {
    if (window.confirm(tr("Disconnect Microsoft 365? Midiora deletes the connection at once."))) disconnect.mutate()
  }

  return (
    <Card className="mt-4">
      <CardHeader>
        <CardTitle>{connected ? tr("Microsoft 365 is connected") : again ? tr("Microsoft 365 needs you to connect again") : tr("Connect Microsoft 365")}</CardTitle>
        <CardDescription>
          {connected
            ? tr("{0}, since {1}.", mine.account, formatTime(mine.connectedAt!))
            : again
              ? tr("Microsoft no longer accepts the connection of {0}. That happens after a new password, for example.", mine.account)
              : tr("Your choice. Midiora works without it, and your colleagues are not told. The audit log of your firm shows it when you connect or disconnect.")}
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3">
        <ul className="list-disc space-y-1 pl-5 text-sm">
          <li>{tr("May read: time, subject and attendees of your appointments, and recipients, subject and time of your mail.")}</li>
          <li>{tr("Never the text of a mail, notes or attachments, and it cannot send or change anything.")}</li>
          <li>
            {tr("Your calendar and sent mail are read only when you open a day in your inbox. Kept of the calendar: finished appointments you organised or accepted, with their time and title, and attendees who belong to a client. Appointments with nobody else in them only when they are clearly for a client.")}
          </li>
          <li>{tr("Never kept: appointments you marked private, all-day, free and out of office.")}</li>
          <li>
            {tr("Kept of the mail you sent: only messages that are clearly for a client, with their time and subject, and recipients who belong to a client. Microsoft does not tell Midiora which messages you marked private. Mail you received is not read.")}
          </li>
          <li>{tr("You can delete each appointment and message below. Disconnecting stops the reading; what was read stays until you delete it or it expires.")}</li>
        </ul>
        <div className="flex flex-wrap items-center gap-2">
          {!connected && (
            <Button disabled={busy} onClick={() => start.mutate()}>
              {again ? tr("Connect again") : tr("Connect my account")}
            </Button>
          )}
          {connected && (
            <Button variant="outline" disabled={busy} onClick={() => check.mutate()}>
              {tr("Check the connection")}
            </Button>
          )}
          {(connected || again) && (
            <Button variant="outline" disabled={busy} onClick={stop}>
              {tr("Disconnect")}
            </Button>
          )}
          {checked && connected && !check.isPending && !check.error && <span className="text-sm text-green-700">{tr("It works.")}</span>}
          <ErrorText>{error ? errorMessage(error) : null}</ErrorText>
        </div>
      </CardContent>
    </Card>
  )
}

export default Microsoft365Card

import type React from "react"
import { useState } from "react"
import { useQueryClient } from "@tanstack/react-query"
import { Check } from "lucide-react"
import { CopyIcon } from "@/components/icons"
import {
  getGetFirmMicrosoft365QueryKey,
  useGetFirmMicrosoft365,
  useSwitchOffFirmMicrosoft365,
  useSwitchOnFirmMicrosoft365,
} from "@/api/generated/endpoints/firm-microsoft365/firm-microsoft365"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { ErrorText } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { errorMessage, formatTime } from "@/lib/forms"
import { constrain, rules } from "@/lib/inputRules"
import { tr } from "@/lib/i18n"

const isId = (text: string) => /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/.test(text)

/** Switches Microsoft 365 on for the firm's own directory, or withdraws it for everyone. */
const FirmMicrosoft365Card: React.FC = () => {
  const queryClient = useQueryClient()
  const [id, setId] = useState("")
  const [copied, setCopied] = useState(false)
  const query = useGetFirmMicrosoft365()
  const done = { mutation: { onSuccess: () => queryClient.invalidateQueries({ queryKey: getGetFirmMicrosoft365QueryKey() }) } }
  const on = useSwitchOnFirmMicrosoft365(done)
  const off = useSwitchOffFirmMicrosoft365(done)
  const firm = query.data?.data
  const error = query.error ?? on.error ?? off.error

  const withdraw = () => {
    if (window.confirm(tr("Switch Microsoft 365 off for the whole firm? Everyone's connection is deleted at once. To use it again, each person connects again.")))
      off.mutate()
  }

  return (
    <Card className="max-w-3xl">
      <CardHeader>
        <CardTitle>Microsoft 365</CardTitle>
        <CardDescription>
          {tr("Lets people connect their own calendar and sent mail, if they want to. Midiora may read times, subjects and names, never the text of a mail, notes or attachments. The firm's Microsoft directory stays the only one that can connect.")}
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        {firm && !firm.available && !firm.directoryId && <p className="text-muted-foreground">{tr("Not available in this installation yet.")}</p>}
        {firm?.available && !firm.directoryId && (
          <form
            className="grid gap-2"
            onSubmit={(e) => {
              e.preventDefault()
              if (isId(id)) on.mutate({ data: { directoryId: id } })
            }}
          >
            <label htmlFor="directory" className="font-medium">
              {tr("Directory (tenant) ID")}
            </label>
            <div className="flex flex-wrap gap-2">
              <Input
                id="directory"
                className="w-96 max-w-full font-mono"
                {...constrain({ value: id, onChange: (e) => setId(e.target.value.trim()) }, rules.id())}
              />
              <Button type="submit" disabled={!isId(id) || on.isPending}>
                {tr("Switch on")}
              </Button>
            </div>
            <p className="text-xs text-muted-foreground">{tr("Your IT finds it in the Microsoft Entra admin center, under Overview.")}</p>
          </form>
        )}
        {firm?.directoryId && (
          <>
            <p>
              {tr("On since {0}, for directory", formatTime(firm.switchedOnAt!))} <span className="break-all font-mono">{firm.directoryId}</span>.
            </p>
            {firm.approvalUrl && (
              <div className="space-y-2">
                <p>
                  {tr("Microsoft lets people connect only after your IT approves Midiora, once. Send this link to a Microsoft 365 administrator of your firm. Approving gives Midiora no access by itself: each person still connects their own account, or doesn't.")}
                </p>
                <div className="flex gap-2">
                  <Input readOnly aria-label={tr("Link for your IT")} className="font-mono text-xs" value={firm.approvalUrl} />
                  <Button
                    variant="outline"
                    onClick={() => void navigator.clipboard.writeText(firm.approvalUrl!).then(() => setCopied(true))}
                  >
                    {copied ? <Check /> : <CopyIcon />} {copied ? tr("Copied") : tr("Copy")}
                  </Button>
                </div>
              </div>
            )}
            <Button variant="outline" disabled={off.isPending} onClick={withdraw}>
              {tr("Switch off for everyone")}
            </Button>
            <p className="text-xs text-muted-foreground">
              {tr("Switching off deletes all connections in Midiora. Your IT can also remove Midiora in the Microsoft Entra admin center, under Enterprise applications.")}
            </p>
          </>
        )}
        <ErrorText>{error ? errorMessage(error) : null}</ErrorText>
      </CardContent>
    </Card>
  )
}

export default FirmMicrosoft365Card

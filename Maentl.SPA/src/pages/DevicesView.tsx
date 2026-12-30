import { useEffect, useState } from "react"
import { useQueryClient } from "@tanstack/react-query"
import { Plus } from "lucide-react"
import {
  getListFirmDevicesQueryKey,
  getListMyDevicesQueryKey,
  useCreateEnrolmentCode,
  useListMyDevices,
  useRevokeDevice,
} from "@/api/generated/endpoints/devices/devices"
import { useGetFirmSettings } from "@/api/generated/endpoints/firm-settings/firm-settings"
import type { DeviceResponse, EnrolmentCodeResponse } from "@/api/generated/model"
import { DeviceTable } from "@/components/DeviceTable"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { CodeText } from "@/components/ui/code-text"
import { ErrorText, PageHeader } from "@/components/ui/field"
import { errorMessage } from "@/lib/forms"

/** Counts down to the code's expiry; the code is useless afterwards. */
const PairingCode: React.FC<{ code: EnrolmentCodeResponse; onClose: () => void }> = ({ code, onClose }) => {
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 1000)
    return () => window.clearInterval(timer)
  }, [])
  const left = Math.max(0, Math.round((new Date(code.expiresAt).getTime() - now) / 1000))

  return (
    <Card className="mb-6">
      <CardHeader>
        <CardTitle>Pairing code</CardTitle>
        <CardDescription>
          Type this code into the Midiora desktop app or browser extension. It works once and only for your account.
        </CardDescription>
      </CardHeader>
      <CardContent className="flex flex-wrap items-center gap-6">
        <span className="rounded-md bg-gray-100 px-4 py-3 text-2xl">
          <CodeText value={code.code.replace("-", "")} className="text-2xl" />
        </span>
        <span className="text-sm text-muted-foreground">
          {left > 0 ? `Valid for ${Math.floor(left / 60)}:${String(left % 60).padStart(2, "0")}` : "Expired: create a new code."}
        </span>
        <Button variant="ghost" onClick={onClose} className="ml-auto">
          Done
        </Button>
      </CardContent>
    </Card>
  )
}

/** What the firm set, for the people it is about. Firm admins change it on the Firm settings page. */
const RecordedCards: React.FC = () => {
  const data = useGetFirmSettings().data?.data
  if (!data) return null
  return (
    <>
      <Card className="mt-8">
        <CardHeader>
          <CardTitle>What the browser extension records</CardTitle>
          <CardDescription>
            On these sites it records the page title and address. On every other site only &quot;Other browsing&quot;,
            without address. Private windows are never recorded.
          </CardDescription>
        </CardHeader>
        <CardContent>
          <p className="text-sm">{data.browserDomains.join(", ") || "No business sites set."}</p>
        </CardContent>
      </Card>
      <Card className="mt-8">
        <CardHeader>
          <CardTitle>Programs that are never recorded</CardTitle>
          <CardDescription>Your firm chose these for everyone. From then on Midiora keeps nothing about them, not even the time.</CardDescription>
        </CardHeader>
        <CardContent>
          <p className="break-words text-sm">{data.excludedApps.join(", ") || "None. Ask your firm admin if a program should be on this list."}</p>
        </CardContent>
      </Card>
      <Card className="mt-8">
        <CardHeader>
          <CardTitle>Reading documents</CardTitle>
          <CardDescription>
            {data.readDocuments
              ? "The desktop app looks on the first pages of an open document for a client number, KvK or VAT number or e-mail address. Only those are kept; the text never leaves your computer."
              : "Off. Your firm chose that Midiora does not open your documents. Only their name and folder are recorded."}
          </CardDescription>
        </CardHeader>
      </Card>
      <Card className="mt-8">
        <CardHeader>
          <CardTitle>How long activity is kept</CardTitle>
          <CardDescription>
            Captured activity is deleted automatically after {data.activityRetentionDays} days. Confirmed time entries
            are kept; they are the firm&apos;s records.
          </CardDescription>
        </CardHeader>
      </Card>
    </>
  )
}

/**
 * Pair the desktop app or browser extension with a one-time code, and revoke your own devices.
 * A revoked device stops at its next request.
 */
const DevicesView: React.FC = () => {
  const queryClient = useQueryClient()
  const [code, setCode] = useState<EnrolmentCodeResponse | null>(null)

  const mine = useListMyDevices()
  const createCode = useCreateEnrolmentCode()
  const revoke = useRevokeDevice({
    mutation: {
      onSuccess: async () => {
        await queryClient.invalidateQueries({ queryKey: getListMyDevicesQueryKey() })
        await queryClient.invalidateQueries({ queryKey: getListFirmDevicesQueryKey() })
      },
    },
  })

  const confirmRevoke = (d: DeviceResponse) => {
    if (window.confirm(`Revoke "${d.name}"? It stops sending activity at once and must be paired again.`))
      revoke.mutate({ id: d.id })
  }
  const error = createCode.error ?? revoke.error ?? mine.error

  return (
    <div>
      <PageHeader title="My devices" description="The desktop app and browser extension that capture your work.">
        <Button onClick={() => createCode.mutate(undefined, { onSuccess: (r) => setCode(r.data) })} disabled={createCode.isPending}>
          <Plus /> Pair a device
        </Button>
      </PageHeader>

      {code && <PairingCode code={code} onClose={() => setCode(null)} />}
      <ErrorText>{error ? errorMessage(error) : null}</ErrorText>
      {mine.data && <DeviceTable devices={mine.data.data} onRevoke={confirmRevoke} busy={revoke.isPending} />}
      <RecordedCards />
    </div>
  )
}

export default DevicesView

import { useEffect, useState } from "react"
import { useQueryClient } from "@tanstack/react-query"
import { Laptop, Plus, Puzzle } from "lucide-react"
import {
  getListFirmDevicesQueryKey,
  getListMyDevicesQueryKey,
  useCreateEnrolmentCode,
  useListFirmDevices,
  useListMyDevices,
  useRevokeDevice,
  useRevokeFirmDevice,
} from "@/api/generated/endpoints/devices/devices"
import {
  getGetFirmSettingsQueryKey,
  useGetFirmSettings,
  useUpdateFirmSettings,
} from "@/api/generated/endpoints/firm-settings/firm-settings"
import { DeviceKind, type DeviceResponse, type EnrolmentCodeResponse, type FirmSettingsResponse } from "@/api/generated/model"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { CodeText } from "@/components/ui/code-text"
import { Badge, ErrorText, PageHeader, Textarea } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table"
import { useAuth } from "@/context/AuthContext"
import { errorMessage } from "@/lib/forms"
import { constrain, rules } from "@/lib/inputRules"
import { can } from "@/lib/roles"

const formatTime = (value: string | null) =>
  value ? new Intl.DateTimeFormat("nl-NL", { dateStyle: "short", timeStyle: "short" }).format(new Date(value)) : "—"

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
          Type this code into the TaxFlow desktop app or browser extension. It works once and only for your account.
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

const DeviceTable: React.FC<{
  devices: DeviceResponse[]
  showOwner?: boolean
  onRevoke: (device: DeviceResponse) => void
  busy: boolean
}> = ({ devices, showOwner, onRevoke, busy }) => (
  <Table>
    <TableHeader>
      <TableRow>
        {showOwner && <TableHead>Colleague</TableHead>}
        <TableHead>Device</TableHead>
        <TableHead>Platform</TableHead>
        <TableHead>Paired</TableHead>
        <TableHead>Last seen</TableHead>
        <TableHead>Status</TableHead>
        <TableHead />
      </TableRow>
    </TableHeader>
    <TableBody>
      {devices.map((d) => (
        <TableRow key={d.id}>
          {showOwner && <TableCell>{d.userName ?? "—"}</TableCell>}
          <TableCell>
            <span className="flex items-center gap-2">
              {d.kind === DeviceKind.Desktop ? <Laptop className="h-4 w-4" /> : <Puzzle className="h-4 w-4" />}
              {d.name}
            </span>
          </TableCell>
          <TableCell>{d.platform ?? "—"}</TableCell>
          <TableCell>{formatTime(d.enrolledAt)}</TableCell>
          <TableCell>{formatTime(d.lastSeenAt)}</TableCell>
          <TableCell>
            {d.revokedAt ? (
              <span title={d.revokedBy ? `by ${d.revokedBy}` : undefined}>
                <Badge tone="red">revoked {formatTime(d.revokedAt)}</Badge>
              </span>
            ) : (
              <Badge tone="green">active</Badge>
            )}
          </TableCell>
          <TableCell className="text-right">
            {!d.revokedAt && (
              <Button size="sm" variant="outline" disabled={busy} onClick={() => onRevoke(d)}>
                Revoke
              </Button>
            )}
          </TableCell>
        </TableRow>
      ))}
      {devices.length === 0 && (
        <TableRow>
          <TableCell colSpan={showOwner ? 7 : 6} className="text-center text-muted-foreground">
            No devices paired yet.
          </TableCell>
        </TableRow>
      )}
    </TableBody>
  </Table>
)

/** Firm admins change it; everyone sees it, because it is their activity. */
const RetentionEditor: React.FC<{ settings: FirmSettingsResponse }> = ({ settings }) => {
  const queryClient = useQueryClient()
  const [days, setDays] = useState(String(settings.activityRetentionDays))
  const update = useUpdateFirmSettings({
    mutation: { onSuccess: () => queryClient.invalidateQueries({ queryKey: getGetFirmSettingsQueryKey() }) },
  })
  const value = Number(days)
  const valid = Number.isInteger(value) && value >= settings.minRetentionDays && value <= settings.maxRetentionDays

  return (
    <form
      className="mt-3 flex flex-wrap items-center gap-3"
      onSubmit={(e) => {
        e.preventDefault()
        if (valid) update.mutate({ data: { activityRetentionDays: value } })
      }}
    >
      <label htmlFor="retention-days" className="text-sm">
        Keep captured activity for
      </label>
      <Input
        id="retention-days"
        {...constrain({ value: days, onChange: (e) => setDays(e.target.value) }, rules.digits(4))}
        className="w-24"
      />
      <span className="text-sm">days</span>
      <Button type="submit" size="sm" disabled={!valid || update.isPending || value === settings.activityRetentionDays}>
        Save
      </Button>
      {!valid && (
        <span className="text-sm text-red-600">
          Between {settings.minRetentionDays} and {settings.maxRetentionDays} days.
        </span>
      )}
      <ErrorText>{update.error ? errorMessage(update.error) : null}</ErrorText>
    </form>
  )
}

/** The firm's business sites: the extension records these with title and address, other sites only as "Other browsing". */
const SitesEditor: React.FC<{ settings: FirmSettingsResponse }> = ({ settings }) => {
  const queryClient = useQueryClient()
  const [text, setText] = useState(settings.browserDomains.join("\n"))
  const update = useUpdateFirmSettings({
    mutation: { onSuccess: () => queryClient.invalidateQueries({ queryKey: getGetFirmSettingsQueryKey() }) },
  })
  const domains = text.split(/[\s,;]+/).map((d) => d.trim()).filter(Boolean)

  return (
    <form
      className="mt-3 grid gap-2"
      onSubmit={(e) => {
        e.preventDefault()
        update.mutate({ data: { browserDomains: domains } })
      }}
    >
      <label htmlFor="browser-sites" className="text-sm font-medium">
        Business sites, one per line (each covers its subdomains)
      </label>
      <Textarea
        id="browser-sites"
        rows={6}
        {...constrain({ value: text, onChange: (e) => setText(e.target.value) }, rules.sites(20000))}
        className="font-mono"
      />
      <div className="flex items-center gap-3">
        <Button type="submit" size="sm" disabled={update.isPending}>
          Save sites
        </Button>
        <ErrorText>{update.error ? errorMessage(update.error) : null}</ErrorText>
      </div>
    </form>
  )
}

const SitesCard: React.FC<{ admin: boolean }> = ({ admin }) => {
  const settings = useGetFirmSettings()
  const data = settings.data?.data
  if (!data) return null
  return (
    <Card className="mt-8">
      <CardHeader>
        <CardTitle>What the browser extension records</CardTitle>
        <CardDescription>
          On these sites it records the page title and address. On every other site only &quot;Other browsing&quot;, without
          address. Private windows are never recorded.
        </CardDescription>
      </CardHeader>
      <CardContent>
        {admin ? (
          <SitesEditor key={data.browserDomains.join(",")} settings={data} />
        ) : (
          <p className="text-sm">{data.browserDomains.join(", ") || "No business sites set."}</p>
        )}
      </CardContent>
    </Card>
  )
}

const RetentionCard: React.FC<{ admin: boolean }> = ({ admin }) => {
  const settings = useGetFirmSettings()
  const data = settings.data?.data
  if (!data) return null
  return (
    <Card className="mt-8">
      <CardHeader>
        <CardTitle>How long activity is kept</CardTitle>
        <CardDescription>
          Captured activity is deleted automatically after {data.activityRetentionDays} days. Confirmed time entries are
          kept; they are the firm's records.
        </CardDescription>
      </CardHeader>
      {admin && (
        <CardContent>
          <RetentionEditor key={data.activityRetentionDays} settings={data} />
        </CardContent>
      )}
    </Card>
  )
}

/**
 * Pair the desktop app or browser extension with a one-time code, and revoke devices.
 * A revoked device stops at its next request. Firm admins see every device in the firm.
 */
const DevicesView: React.FC = () => {
  const { user } = useAuth()
  const works = can(user, "OwnWork") // who only configures has no devices of their own
  const managesDevices = can(user, "DevicesManage")
  const managesSettings = can(user, "SettingsManage")
  const queryClient = useQueryClient()
  const [code, setCode] = useState<EnrolmentCodeResponse | null>(null)

  const mine = useListMyDevices({ query: { enabled: works } })
  const firm = useListFirmDevices({ query: { enabled: managesDevices } })
  const createCode = useCreateEnrolmentCode()
  const onSuccess = async () => {
    await queryClient.invalidateQueries({ queryKey: getListMyDevicesQueryKey() })
    await queryClient.invalidateQueries({ queryKey: getListFirmDevicesQueryKey() })
  }
  const revoke = useRevokeDevice({ mutation: { onSuccess } })
  const revokeInFirm = useRevokeFirmDevice({ mutation: { onSuccess } }) // asks for a fresh code first

  const pair = async () => setCode((await createCode.mutateAsync()).data)
  const confirmRevoke = (d: DeviceResponse, by: typeof revoke | typeof revokeInFirm) => {
    if (window.confirm(`Revoke "${d.name}"? It stops sending activity at once and must be paired again.`)) {
      by.mutate({ id: d.id })
    }
  }

  return (
    <div>
      <PageHeader title="Devices" description="The desktop app and browser extension that capture your work.">
        {works && (
          <Button onClick={pair} disabled={createCode.isPending}>
            <Plus /> Pair a device
          </Button>
        )}
      </PageHeader>

      {code && <PairingCode code={code} onClose={() => setCode(null)} />}
      <ErrorText>
        {createCode.error ? errorMessage(createCode.error) : revoke.error ? errorMessage(revoke.error) : revokeInFirm.error ? errorMessage(revokeInFirm.error) : mine.error ? errorMessage(mine.error) : null}
      </ErrorText>

      {works && (
        <>
          <h2 className="mb-2 mt-4 text-lg font-semibold">My devices</h2>
          <DeviceTable devices={mine.data?.data ?? []} onRevoke={(d) => confirmRevoke(d, revoke)} busy={revoke.isPending} />
        </>
      )}

      {managesDevices && (
        <>
          <h2 className="mb-2 mt-8 text-lg font-semibold">All devices in the firm</h2>
          <DeviceTable devices={firm.data?.data ?? []} showOwner onRevoke={(d) => confirmRevoke(d, revokeInFirm)} busy={revokeInFirm.isPending} />
        </>
      )}

      <SitesCard admin={managesSettings} />
      <RetentionCard admin={managesSettings} />
    </div>
  )
}

export default DevicesView

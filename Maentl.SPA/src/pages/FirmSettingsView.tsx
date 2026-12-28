import type React from "react"
import { useState } from "react"
import { useQueryClient } from "@tanstack/react-query"
import {
  getGetFirmSettingsQueryKey,
  useGetFirmSettings,
  useUpdateFirmSettings,
} from "@/api/generated/endpoints/firm-settings/firm-settings"
import type { FirmSettingsResponse } from "@/api/generated/model"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { ErrorText, PageHeader, Textarea } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import FirmMicrosoft365Card from "@/components/FirmMicrosoft365Card"
import { errorMessage, formatDay } from "@/lib/forms"
import { constrain, rules } from "@/lib/inputRules"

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
      className="flex flex-wrap items-center gap-3"
      onSubmit={(e) => {
        e.preventDefault()
        if (!valid) return
        const shorter = value < settings.activityRetentionDays
        if (shorter && !window.confirm(`Keep activity for ${value} days instead of ${settings.activityRetentionDays}? What is older is deleted for everyone and cannot be brought back.`)) return
        update.mutate({ data: { activityRetentionDays: value } })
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
      className="grid gap-2"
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

/** For a firm where nobody stands above the one partner. The API decides who that is, on every request. */
const SelfApprovalEditor: React.FC<{ settings: FirmSettingsResponse }> = ({ settings }) => {
  const queryClient = useQueryClient()
  const update = useUpdateFirmSettings({
    mutation: { onSuccess: () => queryClient.invalidateQueries({ queryKey: getGetFirmSettingsQueryKey() }) },
  })
  const change = (on: boolean) => {
    if (on && !window.confirm("Let the only partner approve their own time? Nobody else checks it then. Each time is written in the audit log.")) return
    update.mutate({ data: { partnerSelfApproval: on } })
  }

  return (
    <div className="space-y-2">
      <label className="flex items-center gap-2 text-sm">
        <input
          type="checkbox"
          checked={settings.partnerSelfApproval}
          disabled={update.isPending}
          onChange={(e) => change(e.target.checked)}
        />
        The only partner may approve their own time
      </label>
      <ErrorText>{update.error ? errorMessage(update.error) : null}</ErrorText>
    </div>
  )
}

/** Off by default. Everyone reads on My data whether it is on and what it counts. */
const PilotReportEditor: React.FC<{ settings: FirmSettingsResponse }> = ({ settings }) => {
  const queryClient = useQueryClient()
  const update = useUpdateFirmSettings({
    mutation: { onSuccess: () => queryClient.invalidateQueries({ queryKey: getGetFirmSettingsQueryKey() }) },
  })
  const on = settings.pilotReportFrom !== null
  const change = (next: boolean) => {
    const question = next
      ? "Switch the pilot report on? Did you tell everyone who works with Midiora, and the works council if you have one?"
      : "Switch the pilot report off? The weeks counted so far are deleted and cannot be brought back."
    if (window.confirm(question)) update.mutate({ data: { pilotReport: next } })
  }

  return (
    <div className="space-y-2">
      <label className="flex items-center gap-2 text-sm">
        <input type="checkbox" checked={on} disabled={update.isPending} onChange={(e) => change(e.target.checked)} />
        Count weekly totals for the firm&apos;s partners
        {settings.pilotReportFrom && <span className="text-muted-foreground">(on since {formatDay(settings.pilotReportFrom)})</span>}
      </label>
      <ErrorText>{update.error ? errorMessage(update.error) : null}</ErrorText>
    </div>
  )
}

/** What the firm records and how long it is kept. Everyone can read it on their Devices page; only firm admins change it. */
const FirmSettingsView: React.FC = () => {
  const settings = useGetFirmSettings()
  const data = settings.data?.data

  return (
    <div className="max-w-3xl space-y-6">
      <PageHeader title="Firm settings" description={data?.firmName} />
      <ErrorText>{settings.error ? errorMessage(settings.error) : null}</ErrorText>
      {data && (
        <>
          <Card>
            <CardHeader>
              <CardTitle>How long activity is kept</CardTitle>
              <CardDescription>
                Captured activity is deleted automatically after this many days. A shorter period also deletes what is
                older now. Confirmed time entries are kept; they are the firm&apos;s records.
              </CardDescription>
            </CardHeader>
            <CardContent>
              <RetentionEditor key={data.activityRetentionDays} settings={data} />
            </CardContent>
          </Card>
          <Card>
            <CardHeader>
              <CardTitle>What the browser extension records</CardTitle>
              <CardDescription>
                On these sites it records the page title and address. On every other site only &quot;Other
                browsing&quot;, without address. Private windows are never recorded.
              </CardDescription>
            </CardHeader>
            <CardContent>
              <SitesEditor key={data.browserDomains.join(",")} settings={data} />
            </CardContent>
          </Card>
          <FirmMicrosoft365Card />
          <Card>
            <CardHeader>
              <CardTitle>Pilot report</CardTitle>
              <CardDescription>
                Shows partners how often suggestions were right, for the whole firm together. No names, clients or titles, and
                nothing about a week in which fewer than five people decided on suggestions. Counts from the day you switch it on.
              </CardDescription>
            </CardHeader>
            <CardContent>
              <PilotReportEditor settings={data} />
            </CardContent>
          </Card>
          <Card>
            <CardHeader>
              <CardTitle>Approval in a firm with one partner</CardTitle>
              <CardDescription>
                A partner&apos;s time is approved by another partner. With only one partner nobody can, and their time is
                never exported. Turn this on for that case. It has no effect while a second partner is active.
              </CardDescription>
            </CardHeader>
            <CardContent>
              <SelfApprovalEditor settings={data} />
            </CardContent>
          </Card>
        </>
      )}
    </div>
  )
}

export default FirmSettingsView

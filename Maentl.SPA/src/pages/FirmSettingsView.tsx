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
import { errorMessage, formatDay } from "@/lib/forms"
import { constrain, rules } from "@/lib/inputRules"
import { tr } from "@/lib/i18n"
import { trNodes } from "@/lib/trNodes"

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
        if (shorter && !window.confirm(tr("Keep activity for {0} days instead of {1}? What is older is deleted for everyone and cannot be brought back.", value, settings.activityRetentionDays))) return
        update.mutate({ data: { activityRetentionDays: value } })
      }}
    >
      <label htmlFor="retention-days" className="text-sm">
        {tr("Keep captured activity for")}
      </label>
      <Input
        id="retention-days"
        {...constrain({ value: days, onChange: (e) => setDays(e.target.value) }, rules.digits(4))}
        className="w-24"
      />
      <span className="text-sm">{tr("days")}</span>
      <Button type="submit" size="sm" disabled={!valid || update.isPending || value === settings.activityRetentionDays}>
        {tr("Save")}
      </Button>
      {!valid && (
        <span className="text-sm text-red-600">
          {tr("Between {0} and {1} days.", settings.minRetentionDays, settings.maxRetentionDays)}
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
        {tr("Business sites, one per line (each covers its subdomains)")}
      </label>
      <Textarea
        id="browser-sites"
        rows={6}
        {...constrain({ value: text, onChange: (e) => setText(e.target.value) }, rules.sites(20000))}
        className="font-mono"
      />
      <div className="flex items-center gap-3">
        <Button type="submit" size="sm" disabled={update.isPending}>
          {tr("Save sites")}
        </Button>
        <ErrorText>{update.error ? errorMessage(update.error) : null}</ErrorText>
      </div>
    </form>
  )
}

/** Programs people often want left out, by the name Windows gives them. A click adds one; nothing is on the list by itself. */
const commonApps: { label: string; names: string[] }[] = [
  { label: "1Password", names: ["1password"] },
  { label: "Bitwarden", names: ["bitwarden"] },
  { label: "KeePass", names: ["keepass", "keepassxc"] },
  { label: "Signal", names: ["signal"] },
  { label: "Spotify", names: ["spotify"] },
  { label: "Telegram", names: ["telegram"] },
  { label: "WhatsApp", names: ["whatsapp", "whatsapp.root"] },
]

/** Programs nobody's computer records. The tray app follows it within a minute, and the server refuses them too. */
const AppsEditor: React.FC<{ settings: FirmSettingsResponse }> = ({ settings }) => {
  const queryClient = useQueryClient()
  const [text, setText] = useState(settings.excludedApps.join("\n"))
  const update = useUpdateFirmSettings({
    mutation: { onSuccess: () => queryClient.invalidateQueries({ queryKey: getGetFirmSettingsQueryKey() }) },
  })
  const apps = text.split(/[\n,;]+/).map((a) => a.trim()).filter(Boolean)
  const listed = new Set(apps.map((a) => a.toLowerCase().replace(/\.exe$/, "")))
  const missing = commonApps.filter((app) => !app.names.every((name) => listed.has(name)))

  return (
    <form
      className="grid gap-2"
      onSubmit={(e) => {
        e.preventDefault()
        update.mutate({ data: { excludedApps: apps } })
      }}
    >
      <label htmlFor="excluded-apps" className="text-sm font-medium">
        {tr("Programs, one per line")}
      </label>
      <Textarea
        id="excluded-apps"
        rows={4}
        aria-describedby="excluded-apps-help"
        {...constrain({ value: text, onChange: (e) => setText(e.target.value) }, rules.apps(20000))}
        className="font-mono"
      />
      <p id="excluded-apps-help" className="text-sm text-muted-foreground">
        {trNodes("Use the name of the program's file, such as {0} for Signal.exe. You find it in Windows Task Manager, on the Details tab.", <span className="font-mono">signal</span>)}
      </p>
      {missing.length > 0 && (
        <div className="flex flex-wrap items-center gap-2 text-sm">
          {tr("Often added:")}
          {missing.map((app) => (
            <Button
              key={app.label}
              type="button"
              size="sm"
              variant="outline"
              onClick={() => setText([...apps, ...app.names.filter((name) => !listed.has(name))].join("\n"))}
            >
              {app.label}
            </Button>
          ))}
        </div>
      )}
      <div className="flex items-center gap-3">
        <Button type="submit" size="sm" disabled={update.isPending || apps.join("\n") === settings.excludedApps.join("\n")}>
          {tr("Save programs")}
        </Button>
        <ErrorText>{update.error ? errorMessage(update.error) : null}</ErrorText>
      </div>
    </form>
  )
}

/** The tray app follows it within a minute. It never sends the text, whichever way this is set. */
const DocumentsEditor: React.FC<{ settings: FirmSettingsResponse }> = ({ settings }) => {
  const queryClient = useQueryClient()
  const update = useUpdateFirmSettings({
    mutation: { onSuccess: () => queryClient.invalidateQueries({ queryKey: getGetFirmSettingsQueryKey() }) },
  })
  const change = (on: boolean) => {
    if (on && !window.confirm(tr("Let Midiora read the first pages of open documents? Did you tell everyone who works with Midiora, and the works council if you have one?"))) return
    update.mutate({ data: { readDocuments: on } })
  }

  return (
    <div className="space-y-2">
      <label className="flex items-center gap-2 text-sm">
        <input type="checkbox" checked={settings.readDocuments} disabled={update.isPending} onChange={(e) => change(e.target.checked)} />
        {tr("Read the first pages of open documents")}
      </label>
      <ErrorText>{update.error ? errorMessage(update.error) : null}</ErrorText>
    </div>
  )
}

/** For a firm where nobody stands above the one partner. The API decides who that is, on every request. */
const SelfApprovalEditor: React.FC<{ settings: FirmSettingsResponse }> = ({ settings }) => {
  const queryClient = useQueryClient()
  const update = useUpdateFirmSettings({
    mutation: { onSuccess: () => queryClient.invalidateQueries({ queryKey: getGetFirmSettingsQueryKey() }) },
  })
  const change = (on: boolean) => {
    if (on && !window.confirm(tr("Let the only partner approve their own time? Nobody else checks it then. Each time is written in the audit log."))) return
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
        {tr("The only partner may approve their own time")}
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
      ? tr("Switch the pilot report on? Did you tell everyone who works with Midiora, and the works council if you have one?")
      : tr("Switch the pilot report off? The weeks counted so far are deleted and cannot be brought back.")
    if (window.confirm(question)) update.mutate({ data: { pilotReport: next } })
  }

  return (
    <div className="space-y-2">
      <label className="flex items-center gap-2 text-sm">
        <input type="checkbox" checked={on} disabled={update.isPending} onChange={(e) => change(e.target.checked)} />
        {tr("Count weekly totals for the firm's partners")}
        {settings.pilotReportFrom && <span className="text-muted-foreground">{tr("(on since {0})", formatDay(settings.pilotReportFrom))}</span>}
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
      <PageHeader title={tr("General")} description={data?.firmName} />
      <ErrorText>{settings.error ? errorMessage(settings.error) : null}</ErrorText>
      {data && (
        <>
          <Card>
            <CardHeader>
              <CardTitle>{tr("How long activity is kept")}</CardTitle>
              <CardDescription>
                {tr("Captured activity is deleted automatically after this many days. A shorter period also deletes what is older now. Confirmed time entries are kept; they are the firm's records.")}
              </CardDescription>
            </CardHeader>
            <CardContent>
              <RetentionEditor key={data.activityRetentionDays} settings={data} />
            </CardContent>
          </Card>
          <Card>
            <CardHeader>
              <CardTitle>{tr("What the browser extension records")}</CardTitle>
              <CardDescription>
                {tr("On these sites it records the page title and address. On every other site only \"Other browsing\", without address. Private windows are never recorded.")}
              </CardDescription>
            </CardHeader>
            <CardContent>
              <SitesEditor key={data.browserDomains.join(",")} settings={data} />
            </CardContent>
          </Card>
          <Card>
            <CardHeader>
              <CardTitle>{tr("Programs that are never recorded")}</CardTitle>
              <CardDescription>
                {tr("For everyone in the firm, from now on: no name, window title or time. What was recorded before stays until it is deleted as usual. Browsers follow the business sites above.")}
              </CardDescription>
            </CardHeader>
            <CardContent>
              <AppsEditor key={data.excludedApps.join(",")} settings={data} />
            </CardContent>
          </Card>
          <Card>
            <CardHeader>
              <CardTitle>{tr("Reading documents")}</CardTitle>
              <CardDescription>
                {tr("The desktop app looks on the first pages of an open document for a client number, KvK or VAT number or e-mail address, to suggest the right client. The text never leaves the computer. Off: no document is opened, for everyone in the firm. Its name and folder are still recorded, so fewer suggestions will have a client.")}
              </CardDescription>
            </CardHeader>
            <CardContent>
              <DocumentsEditor settings={data} />
            </CardContent>
          </Card>
          <Card>
            <CardHeader>
              <CardTitle>{tr("Pilot report")}</CardTitle>
              <CardDescription>
                {tr("Shows partners how often suggestions were right, for the whole firm together. No names, clients or titles, and nothing about a week in which fewer than five people decided on suggestions. Counts from the day you switch it on.")}
              </CardDescription>
            </CardHeader>
            <CardContent>
              <PilotReportEditor settings={data} />
            </CardContent>
          </Card>
          <Card>
            <CardHeader>
              <CardTitle>{tr("Approval in a firm with one partner")}</CardTitle>
              <CardDescription>
                {tr("A partner's time is approved by another partner. With only one partner nobody can, and their time is never exported. Turn this on for that case. It has no effect while a second partner is active.")}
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

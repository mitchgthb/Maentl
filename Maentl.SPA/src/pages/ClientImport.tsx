import { useState } from "react"
import { useQueryClient } from "@tanstack/react-query"
import { DownloadIcon } from "@/components/icons"
import {
  getClientImportTemplateUrl,
  getListClientsQueryKey,
  useImportClients,
} from "@/api/generated/endpoints/clients/clients"
import { ImportRowStatus, type ClientImportResult } from "@/api/generated/model"
import { Button } from "@/components/ui/button"
import { ShowMore } from "@/components/ui/show-more"
import { useShowMore } from "@/lib/showMore"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { Badge, ErrorText } from "@/components/ui/field"
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table"
import { errorMessage } from "@/lib/forms"
import { fromServer, tr } from "@/lib/i18n"
import { trNodes } from "@/lib/trNodes"

const maxBytes = 5 * 1024 * 1024 // same limit as the server

const statusTone = { Created: "green", Updated: "blue", Error: "red" } as const

/**
 * Two steps: the file is checked first (dry run, nothing saved) and the result shown row by row;
 * only then can it be imported. The server merges: it never deletes clients or contacts.
 */
const ClientImport: React.FC<{ onClose: () => void }> = ({ onClose }) => {
  const queryClient = useQueryClient()
  const [file, setFile] = useState<File | null>(null)
  const [fileError, setFileError] = useState<string | null>(null)
  const [preview, setPreview] = useState<ClientImportResult | null>(null)
  const [done, setDone] = useState<ClientImportResult | null>(null)
  const upload = useImportClients()

  const choose = (f: File | null) => {
    setPreview(null)
    setDone(null)
    upload.reset()
    setFileError(null)
    if (f && !/\.(csv|xlsx)$/i.test(f.name)) return setFileError(tr("Choose a .csv or .xlsx file."))
    if (f && f.size > maxBytes) return setFileError(tr("The file is larger than 5 MB."))
    setFile(f)
  }

  const run = async (dryRun: boolean) => {
    if (!file) return
    const result = (await upload.mutateAsync({ data: { file }, params: { dryRun } })).data
    if (dryRun) setPreview(result)
    else {
      setDone(result)
      setPreview(null)
      await queryClient.invalidateQueries({ queryKey: getListClientsQueryKey() })
    }
  }

  const shown = done ?? preview
  const canImport = preview !== null && preview.created + preview.updated > 0

  // Problems first, so none hides under a long list. Another result starts at the top again.
  const rows = useShowMore(
    [...(shown?.rows ?? [])].sort((a, b) => Number(b.status === ImportRowStatus.Error) - Number(a.status === ImportRowStatus.Error)),
    `${file?.name} ${done}`,
  )

  return (
    <Card className="mb-6">
      <CardHeader>
        <CardTitle>{tr("Import clients")}</CardTitle>
        <CardDescription>
          {tr("CSV or Excel (.xlsx) with client number, name, KvK, VAT, mail domains and contacts. One row per contact; rows with the same client number belong together. Never put BSNs in the file: they are refused.")}
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-4">
        <div className="flex flex-wrap items-center gap-3">
          <input
            type="file"
            accept=".csv,.xlsx,text/csv,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
            onChange={(e) => choose(e.target.files?.[0] ?? null)}
            aria-label={tr("Client file")}
            className="text-sm"
          />
          <Button variant="outline" disabled={!file || upload.isPending} onClick={() => run(true)}>
            {tr("Check file")}
          </Button>
          <Button disabled={!canImport || upload.isPending} onClick={() => run(false)}>
            {tr("Import {0}", preview ? tr("{0} clients", preview.created + preview.updated) : "")}
          </Button>
          <Button variant="link" asChild>
            <a href={getClientImportTemplateUrl()} download>
              <DownloadIcon /> {tr("Template")}
            </a>
          </Button>
          <Button variant="ghost" onClick={onClose} className="ml-auto">
            {tr("Close")}
          </Button>
        </div>

        <ErrorText>{fileError ?? (upload.error ? errorMessage(upload.error) : null)}</ErrorText>

        {shown && (
          <div className="space-y-3">
            <p className="text-sm">
              {done ? tr("Imported: ") : tr("Check result (nothing saved yet): ")}
              <strong>{shown.created}</strong> {trNodes("new, {0} updated, {1} with errors.{2}", <strong>{shown.updated}</strong>, <strong>{shown.errors}</strong>, !done && shown.errors > 0 && tr(" Rows with errors are skipped."))}
            </p>
            {shown.warnings.length > 0 && (
              <ul className="list-disc pl-5 text-sm text-amber-700">
                {shown.warnings.map((w) => (
                  <li key={w}>{fromServer(w)}</li>
                ))}
              </ul>
            )}
            <Table>
              <TableHeader>
                <TableRow>
                  <TableHead>{tr("Row")}</TableHead>
                  <TableHead>{tr("Client number")}</TableHead>
                  <TableHead>{tr("Result")}</TableHead>
                  <TableHead>{tr("Notes")}</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {rows.visible.map((r) => (
                  <TableRow key={`${r.row}-${r.clientNumber}`}>
                    <TableCell>{r.row}</TableCell>
                    <TableCell className="font-mono">{r.clientNumber ?? "—"}</TableCell>
                    <TableCell>
                      <Badge tone={statusTone[r.status]}>{tr(r.status)}</Badge>
                    </TableCell>
                    <TableCell className="text-sm">{r.messages.map(fromServer).join(" ")}</TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
            <ShowMore list={rows} />
          </div>
        )}
      </CardContent>
    </Card>
  )
}

export default ClientImport

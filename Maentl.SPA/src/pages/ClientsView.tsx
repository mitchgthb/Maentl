import { useState } from "react"
import { useForm } from "react-hook-form"
import { useQueryClient } from "@tanstack/react-query"
import { Plus, Upload } from "lucide-react"
import {
  getListClientsQueryKey,
  useCreateClient,
  useListClients,
  useUpdateClient,
} from "@/api/generated/endpoints/clients/clients"
import { CreateClientBody } from "@/api/generated/zod/clients/clients.zod"
import type { ClientRequest, ClientResponse } from "@/api/generated/model"
import { Button } from "@/components/ui/button"
import { ShowMore } from "@/components/ui/show-more"
import { useShowMore } from "@/lib/showMore"
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card"
import { Badge, ErrorText, Field, PageHeader } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table"
import ClientImport from "@/pages/ClientImport"
import { useAuth } from "@/context/AuthContext"
import { blankToNull, errorMessage, payloadResolver, splitList, splitNames } from "@/lib/forms"
import { constrain, rules } from "@/lib/inputRules"
import { can } from "@/lib/roles"

interface ClientForm {
  clientNumber: string
  name: string
  kvkNumber: string
  vatNumber: string
  emailDomains: string
  folderPatterns: string
  isActive: boolean
}

const toForm = (c?: ClientResponse): ClientForm => ({
  clientNumber: c?.clientNumber ?? "",
  name: c?.name ?? "",
  kvkNumber: c?.kvkNumber ?? "",
  vatNumber: c?.vatNumber ?? "",
  emailDomains: c?.emailDomains.join(", ") ?? "",
  folderPatterns: c?.folderPatterns.join(", ") ?? "",
  isActive: c?.isActive ?? true,
})

const ClientEditor: React.FC<{ client?: ClientResponse; onDone: () => void }> = ({ client, onDone }) => {
  const queryClient = useQueryClient()
  const create = useCreateClient()
  const update = useUpdateClient()
  const mutation = client ? update : create

  const form = useForm<ClientForm, unknown, ClientRequest>({
    defaultValues: toForm(client),
    resolver: payloadResolver(CreateClientBody, (v: ClientForm) => ({
      clientNumber: v.clientNumber.trim(),
      name: v.name.trim(),
      kvkNumber: blankToNull(v.kvkNumber),
      vatNumber: blankToNull(v.vatNumber)?.toUpperCase().replace(/[\s.]/g, "") ?? null,
      emailDomains: splitList(v.emailDomains).map((d) => d.toLowerCase()),
      folderPatterns: splitNames(v.folderPatterns),
      // Contacts are kept as they are; the import keeps them up to date.
      contacts: client?.contacts.map(({ name, email, phone }) => ({ name, email, phone })) ?? [],
      isActive: v.isActive,
    })),
  })
  const { errors } = form.formState

  const submit = form.handleSubmit(async (body) => {
    if (client) await update.mutateAsync({ id: client.id, data: body })
    else await create.mutateAsync({ data: body })
    await queryClient.invalidateQueries({ queryKey: getListClientsQueryKey() })
    onDone()
  })

  return (
    <Card className="mb-6">
      <CardHeader>
        <CardTitle>{client ? `Edit ${client.name}` : "New client"}</CardTitle>
      </CardHeader>
      <CardContent>
        <form onSubmit={submit} className="grid gap-4 md:grid-cols-2" noValidate>
          <Field label="Client number" error={errors.clientNumber?.message}>
            <Input {...constrain(form.register("clientNumber"), rules.clientNumber())} autoComplete="off" />
          </Field>
          <Field label="Name" error={errors.name?.message}>
            <Input {...constrain(form.register("name"), rules.line(200))} autoComplete="off" />
          </Field>
          <Field label="KvK number (8 digits)" error={errors.kvkNumber?.message}>
            <Input {...constrain(form.register("kvkNumber"), rules.kvk())} autoComplete="off" />
          </Field>
          <Field label="VAT number (NL…B..)" error={errors.vatNumber?.message}>
            <Input {...constrain(form.register("vatNumber"), rules.vat())} placeholder="NL123456789B01" autoComplete="off" />
          </Field>
          <Field label="Mail domains (comma separated)" error={errors.emailDomains?.message}>
            <Input {...constrain(form.register("emailDomains"), rules.domains(1000))} placeholder="jansen.nl" autoComplete="off" />
          </Field>
          <Field label="Folder name patterns (comma separated)" error={errors.folderPatterns?.message}>
            <Input {...constrain(form.register("folderPatterns"), rules.folders(1000))} placeholder="1001 Jansen" autoComplete="off" />
          </Field>
          <label className="flex items-center gap-2 text-sm">
            <input type="checkbox" {...form.register("isActive")} /> Active
          </label>
          <div className="flex items-center justify-end gap-2 md:col-span-2">
            <ErrorText>{mutation.error ? errorMessage(mutation.error) : null}</ErrorText>
            <Button type="button" variant="outline" onClick={onDone}>
              Cancel
            </Button>
            <Button type="submit" disabled={form.formState.isSubmitting}>
              Save
            </Button>
          </div>
        </form>
      </CardContent>
    </Card>
  )
}

const ClientsView: React.FC = () => {
  const { user } = useAuth()
  const canEdit = can(user, "ClientsEdit")
  const [search, setSearch] = useState("")
  const [includeInactive, setIncludeInactive] = useState(false)
  const [editing, setEditing] = useState<ClientResponse | "new" | null>(null)
  const [importing, setImporting] = useState(false)

  const clients = useListClients({ search: search.trim() || undefined, includeInactive })
  const rows = clients.data?.data ?? []
  const shown = useShowMore(rows, `${search} ${includeInactive}`)

  return (
    <div>
      <PageHeader title="Clients" description="Client numbers, mail domains and contacts used to link work to clients.">
        {canEdit && (
          <>
            <Button variant="outline" onClick={() => setImporting((v) => !v)}>
              <Upload /> Import
            </Button>
            <Button onClick={() => setEditing("new")}>
              <Plus /> New client
            </Button>
          </>
        )}
      </PageHeader>

      {importing && <ClientImport onClose={() => setImporting(false)} />}
      {editing && (
        <ClientEditor
          key={editing === "new" ? "new" : editing.id}
          client={editing === "new" ? undefined : editing}
          onDone={() => setEditing(null)}
        />
      )}

      <div className="mb-4 flex flex-wrap items-center gap-4">
        <Input
          className="max-w-sm"
          placeholder="Search name or number"
          {...constrain({ value: search, onChange: (e) => setSearch(e.target.value) }, rules.line(100))}
          aria-label="Search clients"
        />
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={includeInactive} onChange={(e) => setIncludeInactive(e.target.checked)} />
          Show inactive
        </label>
      </div>

      <ErrorText>{clients.error ? errorMessage(clients.error) : null}</ErrorText>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>Number</TableHead>
            <TableHead>Name</TableHead>
            <TableHead>KvK</TableHead>
            <TableHead>VAT</TableHead>
            <TableHead>Mail domains</TableHead>
            <TableHead>Contacts</TableHead>
            {canEdit && <TableHead />}
          </TableRow>
        </TableHeader>
        <TableBody>
          {shown.visible.map((c) => (
            <TableRow key={c.id}>
              <TableCell className="font-mono">{c.clientNumber}</TableCell>
              <TableCell>
                {c.name} {!c.isActive && <Badge>inactive</Badge>}
              </TableCell>
              <TableCell>{c.kvkNumber ?? "—"}</TableCell>
              <TableCell>{c.vatNumber ?? "—"}</TableCell>
              <TableCell>{c.emailDomains.join(", ") || "—"}</TableCell>
              <TableCell title={c.contacts.map((x) => x.email ?? x.name).join("\n")}>{c.contacts.length}</TableCell>
              {canEdit && (
                <TableCell className="text-right">
                  <Button variant="ghost" size="sm" onClick={() => setEditing(c)}>
                    Edit
                  </Button>
                </TableCell>
              )}
            </TableRow>
          ))}
          {!clients.isPending && rows.length === 0 && (
            <TableRow>
              <TableCell colSpan={7} className="text-center text-muted-foreground">
                No clients found.
              </TableCell>
            </TableRow>
          )}
        </TableBody>
      </Table>
      <ShowMore list={shown} serverMax={500} />
    </div>
  )
}

export default ClientsView

import { useState } from "react"
import { Controller, useForm } from "react-hook-form"
import { useQueryClient } from "@tanstack/react-query"
import { Plus } from "lucide-react"
import {
  getListDossiersQueryKey,
  useCreateDossier,
  useListDossiers,
  useSetDossierStatus,
} from "@/api/generated/endpoints/dossiers/dossiers"
import { useListServiceTypes } from "@/api/generated/endpoints/service-types/service-types"
import { CreateDossierBody } from "@/api/generated/zod/dossiers/dossiers.zod"
import { ChargeBasis, DossierStatus, type DossierRequest } from "@/api/generated/model"
import { Button } from "@/components/ui/button"
import { ShowMore } from "@/components/ui/show-more"
import { useShowMore } from "@/lib/showMore"
import { Combobox } from "@/components/ui/combobox"
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card"
import { ErrorText, Field, PageHeader, Select, Textarea } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table"
import { Link } from "react-router"
import { useAuth } from "@/context/AuthContext"
import { blankToNull, errorMessage, payloadResolver } from "@/lib/forms"
import { chargeBases, chargeBasisLabel } from "@/lib/chargeBasis"
import { constrain, rules } from "@/lib/inputRules"
import { can } from "@/lib/roles"
import { useClientChoices } from "@/lib/workChoices"

const statusLabels: Record<DossierStatus, string> = {
  WaitingForDocuments: "Waiting for documents",
  InProgress: "In progress",
  ForApproval: "For approval",
  Filed: "Filed",
  Closed: "Closed",
}

interface DossierForm {
  clientId: string
  serviceTypeId: string
  taxYear: string
  deadline: string
  chargeBasis: ChargeBasis
  notes: string
}

const DossierEditor: React.FC<{ onDone: () => void }> = ({ onDone }) => {
  const queryClient = useQueryClient()
  const clients = useClientChoices()
  const services = useListServiceTypes()
  const create = useCreateDossier()

  const form = useForm<DossierForm, unknown, DossierRequest>({
    defaultValues: {
      clientId: "",
      serviceTypeId: "",
      taxYear: String(new Date().getFullYear() - 1),
      deadline: "",
      chargeBasis: ChargeBasis.Standard,
      notes: "",
    },
    resolver: payloadResolver(CreateDossierBody, (v: DossierForm) => ({
      clientId: v.clientId,
      serviceTypeId: v.serviceTypeId,
      taxYear: Number(v.taxYear),
      deadline: blankToNull(v.deadline),
      chargeBasis: v.chargeBasis,
      status: DossierStatus.WaitingForDocuments,
      notes: blankToNull(v.notes),
    })),
  })
  const { errors } = form.formState

  // New dossiers take the service's charge basis unless changed.
  const pickService = (id: string) => {
    const service = services.data?.data.find((s) => s.id === id)
    if (service) form.setValue("chargeBasis", service.chargeBasis)
  }

  const submit = form.handleSubmit(async (body) => {
    await create.mutateAsync({ data: body })
    await queryClient.invalidateQueries({ queryKey: getListDossiersQueryKey() })
    onDone()
  })

  return (
    <Card className="mb-6">
      <CardHeader>
        <CardTitle>New dossier</CardTitle>
      </CardHeader>
      <CardContent>
        <form onSubmit={submit} className="grid gap-4 md:grid-cols-3" noValidate>
          <Field label="Client" error={errors.clientId && "Choose a client."}>
            <Controller
              control={form.control}
              name="clientId"
              render={({ field }) => (
                <Combobox
                  aria-label="Client"
                  value={field.value}
                  onChange={field.onChange}
                  options={clients.options}
                  onSearch={clients.onSearch}
                  loading={clients.loading}
                  placeholder="Type a client name or number…"
                  emptyLabel="Choose a client…"
                />
              )}
            />
          </Field>
          <Field label="Service" error={errors.serviceTypeId && "Choose a service."}>
            <Select {...form.register("serviceTypeId", { onChange: (e) => pickService(e.target.value) })}>
              <option value="">Choose…</option>
              {services.data?.data.map((s) => (
                <option key={s.id} value={s.id}>
                  {s.name}
                </option>
              ))}
            </Select>
          </Field>
          <Field label="Tax year" error={errors.taxYear?.message}>
            <Input {...constrain(form.register("taxYear"), rules.year())} placeholder="2025" autoComplete="off" />
          </Field>
          <Field label="Deadline" error={errors.deadline?.message}>
            <Input type="date" min="2000-01-01" max="2100-12-31" {...form.register("deadline")} />
          </Field>
          <Field label="Charge basis" error={errors.chargeBasis?.message}>
            <Select {...form.register("chargeBasis")}>
              {chargeBases.map((b) => (
                <option key={b.basis} value={b.basis}>
                  {b.label}
                </option>
              ))}
            </Select>
          </Field>
          <Field label="Notes" error={errors.notes?.message} className="md:col-span-3">
            <Textarea {...constrain(form.register("notes"), rules.lines(2000))} />
          </Field>
          <div className="flex items-center justify-end gap-2 md:col-span-3">
            <ErrorText>{create.error ? errorMessage(create.error) : null}</ErrorText>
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

const DossiersView: React.FC = () => {
  const { user } = useAuth()
  const canEdit = can(user, "ClientsEdit")
  const queryClient = useQueryClient()
  const [creating, setCreating] = useState(false)
  const [clientId, setClientId] = useState("")
  const [taxYear, setTaxYear] = useState("")
  const [status, setStatus] = useState<DossierStatus | "">("")

  const clients = useClientChoices()
  const dossiers = useListDossiers({
    clientId: clientId || undefined,
    taxYear: taxYear.length === 4 ? Number(taxYear) : undefined, // only a whole year filters
    status: status || undefined,
  })
  const setDossierStatus = useSetDossierStatus({
    mutation: { onSuccess: () => queryClient.invalidateQueries({ queryKey: getListDossiersQueryKey() }) },
  })
  const rows = dossiers.data?.data ?? []
  const shown = useShowMore(rows, `${clientId} ${taxYear} ${status}`)

  return (
    <div>
      <PageHeader title="Dossiers" description="One dossier per client, service and tax year.">
        {!can(user, "ServicesEdit") && (
          <Link to="/services" className="self-center text-sm text-muted-foreground underline">
            Services and rates
          </Link>
        )}
        {canEdit && (
          <Button onClick={() => setCreating(true)}>
            <Plus /> New dossier
          </Button>
        )}
      </PageHeader>

      {creating && <DossierEditor onDone={() => setCreating(false)} />}

      <div className="mb-4 grid max-w-3xl gap-4 md:grid-cols-3">
        <Combobox
          aria-label="Filter by client"
          value={clientId}
          onChange={setClientId}
          options={clients.options}
          onSearch={clients.onSearch}
          loading={clients.loading}
          placeholder="Type a client name or number…"
          emptyLabel="All clients"
        />
        <Input
          placeholder="Tax year"
          {...constrain({ value: taxYear, onChange: (e) => setTaxYear(e.target.value) }, rules.year())}
          aria-label="Filter by tax year"
        />
        <Select value={status} onChange={(e) => setStatus(e.target.value as DossierStatus | "")} aria-label="Filter by status">
          <option value="">All statuses</option>
          {Object.values(DossierStatus).map((s) => (
            <option key={s} value={s}>
              {statusLabels[s]}
            </option>
          ))}
        </Select>
      </div>

      <ErrorText>
        {dossiers.error ? errorMessage(dossiers.error) : setDossierStatus.error ? errorMessage(setDossierStatus.error) : null}
      </ErrorText>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>Client</TableHead>
            <TableHead>Service</TableHead>
            <TableHead>Year</TableHead>
            <TableHead>Deadline</TableHead>
            <TableHead>Basis</TableHead>
            <TableHead>Status</TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          {shown.visible.map((d) => (
            <TableRow key={d.id}>
              <TableCell>
                <span className="font-mono">{d.clientNumber}</span> {d.clientName}
              </TableCell>
              <TableCell>{d.serviceTypeName}</TableCell>
              <TableCell>{d.taxYear}</TableCell>
              <TableCell>{d.deadline ?? "—"}</TableCell>
              <TableCell>{chargeBasisLabel(d.chargeBasis)}</TableCell>
              <TableCell>
                <Select
                  className="h-9 w-48 py-1"
                  value={d.status}
                  disabled={setDossierStatus.isPending || !can(user, "OwnWork")}
                  aria-label={`Status of ${d.title}`}
                  onChange={(e) => setDossierStatus.mutate({ id: d.id, data: { status: e.target.value as DossierStatus } })}
                >
                  {Object.values(DossierStatus).map((s) => (
                    <option key={s} value={s}>
                      {statusLabels[s]}
                    </option>
                  ))}
                </Select>
              </TableCell>
            </TableRow>
          ))}
          {!dossiers.isPending && rows.length === 0 && (
            <TableRow>
              <TableCell colSpan={6} className="text-center text-muted-foreground">
                No dossiers found.
              </TableCell>
            </TableRow>
          )}
        </TableBody>
      </Table>
      <ShowMore list={shown} serverMax={1000} />
    </div>
  )
}

export default DossiersView

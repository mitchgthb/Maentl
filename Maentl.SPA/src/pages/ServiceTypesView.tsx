import { useState } from "react"
import { useForm, useWatch, type UseFormRegisterReturn } from "react-hook-form"
import { useQueryClient } from "@tanstack/react-query"
import { Plus } from "lucide-react"
import {
  getListServiceTypesQueryKey,
  useCancelServicePrice,
  useCreateServiceType,
  useListServiceTypes,
  useSetServicePrice,
  useUpdateServiceType,
} from "@/api/generated/endpoints/service-types/service-types"
import { CreateServiceTypeBody, SetServicePriceBody, UpdateServiceTypeBody } from "@/api/generated/zod/service-types/service-types.zod"
import {
  ChargeBasis,
  type ServicePriceRequest,
  type ServiceTypeRequest,
  type ServiceTypeResponse,
  type ServiceTypeUpdateRequest,
} from "@/api/generated/model"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card"
import { Badge, ErrorText, Field, PageHeader, Select } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table"
import { useAuth } from "@/context/AuthContext"
import { chargeBases, chargeBasisExplains, chargeBasisLabel, usesFee } from "@/lib/chargeBasis"
import { errorMessage, formatDay, formatMinutes, formatMoney, isoDate, payloadResolver, toNumberOrNull } from "@/lib/forms"
import { constrain, rules } from "@/lib/inputRules"
import { can } from "@/lib/roles"
import { tr } from "@/lib/i18n"

interface ServiceTypeForm {
  name: string
  standardMinutes: string
  chargeBasis: ChargeBasis
  hourlyRate: string
  fixedFee: string
  isInternal: boolean
  isActive: boolean
  feeOncePerDossier: boolean
}

const noService: ServiceTypeForm = {
  name: "",
  standardMinutes: "60",
  chargeBasis: ChargeBasis.Standard,
  hourlyRate: "",
  fixedFee: "",
  isInternal: false,
  isActive: true,
  feeOncePerDossier: false,
}

const BasisSelect = ({ registration, basis, disabled, error }: { registration: UseFormRegisterReturn; basis: ChargeBasis; disabled?: boolean; error?: string }) => (
  <Field label={tr("Charge basis")} error={error} className="md:col-span-3">
    <Select {...registration} disabled={disabled}>
      {chargeBases.map((b) => (
        <option key={b.basis} value={b.basis}>
          {b.label}
        </option>
      ))}
    </Select>
    {!disabled && <span className="text-xs text-muted-foreground">{chargeBasisExplains(basis)}</span>}
  </Field>
)

/** A new service, with the price it starts with. */
const NewService: React.FC<{ onDone: () => void }> = ({ onDone }) => {
  const queryClient = useQueryClient()
  const create = useCreateServiceType()
  const form = useForm<ServiceTypeForm, unknown, ServiceTypeRequest>({
    defaultValues: noService,
    resolver: payloadResolver(CreateServiceTypeBody, (v: ServiceTypeForm) => ({
      name: v.name.trim(),
      standardMinutes: Number(v.standardMinutes),
      chargeBasis: v.chargeBasis,
      hourlyRate: v.isInternal ? null : toNumberOrNull(v.hourlyRate),
      fixedFee: v.isInternal ? null : toNumberOrNull(v.fixedFee),
      isInternal: v.isInternal,
      isActive: v.isActive,
      feeOncePerDossier: !v.isInternal && v.feeOncePerDossier,
    })),
  })
  const { errors } = form.formState
  const internal = useWatch({ control: form.control, name: "isInternal" })
  const basis = useWatch({ control: form.control, name: "chargeBasis" })

  const submit = form.handleSubmit(async (body) => {
    await create.mutateAsync({ data: body })
    await queryClient.invalidateQueries({ queryKey: getListServiceTypesQueryKey() })
    onDone()
  })

  return (
    <Card className="mb-6">
      <CardHeader>
        <CardTitle>{tr("New service")}</CardTitle>
      </CardHeader>
      <CardContent>
        <form onSubmit={submit} className="grid gap-4 md:grid-cols-3" noValidate>
          <Field label={tr("Name")} error={errors.name?.message} className="md:col-span-3">
            <Input {...constrain(form.register("name"), rules.line(200))} placeholder="IB-aangifte" autoComplete="off" />
          </Field>
          <label className="flex items-center gap-2 text-sm md:col-span-3">
            <input type="checkbox" {...form.register("isInternal")} />
            {tr("Internal category (training, office work, sales…): not billed, not used on client dossiers")}
          </label>
          <BasisSelect registration={form.register("chargeBasis")} basis={basis} disabled={internal} error={errors.chargeBasis?.message} />
          <Field label={tr("Standard minutes")} error={errors.standardMinutes?.message}>
            <Input {...constrain(form.register("standardMinutes"), rules.digits(5))} autoComplete="off" />
          </Field>
          <Field label={tr("Hourly rate (€)")} error={errors.hourlyRate?.message}>
            <Input {...constrain(form.register("hourlyRate"), rules.money(5))} placeholder="125.00" disabled={internal} autoComplete="off" />
          </Field>
          <Field label={tr("Standard fee (€)")} error={errors.fixedFee?.message}>
            <Input {...constrain(form.register("fixedFee"), rules.money(7))} placeholder="450.00" disabled={internal} autoComplete="off" />
          </Field>
          {!internal && <p className="text-xs text-muted-foreground md:col-span-3">{feeHint}</p>}
          {!internal && usesFee(basis) && (
            <label className="flex items-start gap-2 text-sm md:col-span-3">
              <input type="checkbox" className="mt-1" {...form.register("feeOncePerDossier")} />
              <span>
                {tr("Charge the standard fee once per dossier")}
                <span className="block text-xs text-muted-foreground">
                  {tr("On: for a tax return worked on in several sittings, by anyone. Extra time is counted over all of it. Off: every time entry gets the fee, as for a mail, a meeting or a return per quarter.")}
                </span>
              </span>
            </label>
          )}
          <label className="flex items-center gap-2 text-sm">
            <input type="checkbox" {...form.register("isActive")} /> {tr("Active")}
          </label>
          <div className="flex items-center justify-end gap-2 md:col-span-2">
            <ErrorText>{create.error ? errorMessage(create.error) : null}</ErrorText>
            <Button type="button" variant="outline" onClick={onDone}>
              {tr("Cancel")}
            </Button>
            <Button type="submit" disabled={form.formState.isSubmitting}>
              {tr("Save")}
            </Button>
          </div>
        </form>
      </CardContent>
    </Card>
  )
}

const feeHint = tr("Without a standard fee, the standard time at the hourly rate is used.")

interface PriceForm {
  validFrom: string
  standardMinutes: string
  hourlyRate: string
  fixedFee: string
}

/** Every price of a service, and a new one from a chosen date. */
const Prices: React.FC<{ service: ServiceTypeResponse }> = ({ service }) => {
  const queryClient = useQueryClient()
  const refresh = { mutation: { onSuccess: () => queryClient.invalidateQueries({ queryKey: getListServiceTypesQueryKey() }) } }
  const set = useSetServicePrice(refresh)
  const cancel = useCancelServicePrice(refresh)
  const today = isoDate(new Date())
  const current = [...service.prices].reverse().find((p) => p.validFrom <= today)

  const form = useForm<PriceForm, unknown, ServicePriceRequest>({
    defaultValues: {
      validFrom: today,
      standardMinutes: String(service.standardMinutes),
      hourlyRate: service.hourlyRate?.toString() ?? "",
      fixedFee: service.fixedFee?.toString() ?? "",
    },
    resolver: payloadResolver(SetServicePriceBody, (v: PriceForm) => ({
      standardMinutes: Number(v.standardMinutes),
      hourlyRate: toNumberOrNull(v.hourlyRate),
      fixedFee: toNumberOrNull(v.fixedFee),
    })),
  })
  const { errors } = form.formState
  const validFrom = useWatch({ control: form.control, name: "validFrom" })
  const corrects = service.prices.some((p) => p.validFrom === validFrom)

  const submit = form.handleSubmit((body) => set.mutateAsync({ id: service.id, validFrom, data: body }).catch(() => undefined))
  const error = set.error ?? cancel.error

  return (
    <div className="mt-6 border-t pt-4">
      <h3 className="mb-2 font-semibold">{tr("Prices")}</h3>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>{tr("From")}</TableHead>
            <TableHead>{tr("Standard time")}</TableHead>
            <TableHead>{tr("Hourly rate")}</TableHead>
            <TableHead>{tr("Standard fee")}</TableHead>
            <TableHead />
          </TableRow>
        </TableHeader>
        <TableBody>
          {service.prices.map((p, i) => (
            <TableRow key={p.id}>
              <TableCell>
                {i === 0 ? tr("The beginning") : formatDay(p.validFrom)} {p === current && <Badge tone="green">{tr("now")}</Badge>}
                {p.validFrom > today && <Badge tone="blue">{tr("planned")}</Badge>}
              </TableCell>
              <TableCell>{formatMinutes(p.standardMinutes)}</TableCell>
              <TableCell>{formatMoney(p.hourlyRate)}</TableCell>
              <TableCell>{formatMoney(p.fixedFee)}</TableCell>
              <TableCell className="text-right">
                {p.validFrom > today && (
                  <Button
                    type="button"
                    variant="ghost"
                    size="sm"
                    disabled={cancel.isPending}
                    onClick={() => cancel.mutate({ id: service.id, validFrom: p.validFrom })}
                  >
                    {tr("Take back")}
                  </Button>
                )}
              </TableCell>
            </TableRow>
          ))}
        </TableBody>
      </Table>

      <form onSubmit={submit} className="mt-4 grid gap-4 md:grid-cols-4" noValidate>
        <Field label={tr("New price from")}>
          <Input type="date" min="2000-01-01" max="2100-12-31" {...form.register("validFrom")} />
        </Field>
        <Field label={tr("Standard minutes")} error={errors.standardMinutes?.message}>
          <Input {...constrain(form.register("standardMinutes"), rules.digits(5))} autoComplete="off" />
        </Field>
        <Field label={tr("Hourly rate (€)")} error={errors.hourlyRate?.message}>
          <Input {...constrain(form.register("hourlyRate"), rules.money(5))} autoComplete="off" />
        </Field>
        <Field label={tr("Standard fee (€)")} error={errors.fixedFee?.message}>
          <Input {...constrain(form.register("fixedFee"), rules.money(7))} autoComplete="off" />
        </Field>
        <p className="text-xs text-muted-foreground md:col-span-3">
          {tr("Work done on or after this date is charged at the new price, drafts included. Time that is already confirmed keeps its amount. {0}", feeHint)}
        </p>
        <div className="flex items-start justify-end">
          <Button type="submit" disabled={set.isPending || validFrom === ""}>
            {corrects ? tr("Correct this price") : tr("Set price")}
          </Button>
        </div>
        <div className="md:col-span-4">
          <ErrorText>{error ? errorMessage(error) : null}</ErrorText>
        </div>
      </form>
    </div>
  )
}

interface ServiceForm {
  name: string
  chargeBasis: ChargeBasis
  isActive: boolean
  feeOncePerDossier: boolean
}

const EditService: React.FC<{ service: ServiceTypeResponse; onDone: () => void }> = ({ service, onDone }) => {
  const queryClient = useQueryClient()
  const update = useUpdateServiceType()
  const form = useForm<ServiceForm, unknown, ServiceTypeUpdateRequest>({
    defaultValues: { name: service.name, chargeBasis: service.chargeBasis, isActive: service.isActive, feeOncePerDossier: service.feeOncePerDossier },
    resolver: payloadResolver(UpdateServiceTypeBody, (v: ServiceForm) => ({
      name: v.name.trim(),
      chargeBasis: v.chargeBasis,
      isActive: v.isActive,
      feeOncePerDossier: v.feeOncePerDossier,
    })),
  })
  const { errors } = form.formState
  const basis = useWatch({ control: form.control, name: "chargeBasis" })

  const submit = form.handleSubmit(async (body) => {
    await update.mutateAsync({ id: service.id, data: body })
    await queryClient.invalidateQueries({ queryKey: getListServiceTypesQueryKey() })
    onDone()
  })

  return (
    <Card className="mb-6">
      <CardHeader>
        <CardTitle>{tr("Edit {0}", service.name)}</CardTitle>
      </CardHeader>
      <CardContent>
        <form onSubmit={submit} className="grid gap-4 md:grid-cols-3" noValidate>
          <Field label={tr("Name")} error={errors.name?.message} className="md:col-span-3">
            <Input {...constrain(form.register("name"), rules.line(200))} autoComplete="off" />
          </Field>
          {!service.isInternal && (
            <>
              <BasisSelect registration={form.register("chargeBasis")} basis={basis} error={errors.chargeBasis?.message} />
              <p className="text-xs text-muted-foreground md:col-span-3">
                {tr("New dossiers start with this basis. Dossiers that already exist keep their own.")}
              </p>
            </>
          )}
          {!service.isInternal && (
            <label className="flex items-start gap-2 text-sm md:col-span-3">
              <input type="checkbox" className="mt-1" {...form.register("feeOncePerDossier")} />
              <span>
                {tr("Charge the standard fee once per dossier")}
                <span className="block text-xs text-muted-foreground">
                  {tr("On: for a tax return worked on in several sittings, by anyone. Extra time is counted over all of it. Off: every time entry gets the fee, as for a mail, a meeting or a return per quarter.")}
                </span>
              </span>
            </label>
          )}
          <label className="flex items-center gap-2 text-sm">
            <input type="checkbox" {...form.register("isActive")} /> {tr("Active")}
          </label>
          <div className="flex items-center justify-end gap-2 md:col-span-2">
            <ErrorText>{update.error ? errorMessage(update.error) : null}</ErrorText>
            <Button type="button" variant="outline" onClick={onDone}>
              {tr("Close")}
            </Button>
            <Button type="submit" disabled={form.formState.isSubmitting}>
              {tr("Save")}
            </Button>
          </div>
        </form>
        {!service.isInternal && <Prices service={service} />}
      </CardContent>
    </Card>
  )
}

const ServiceTypesView: React.FC = () => {
  const { user } = useAuth()
  const canEdit = can(user, "ServicesEdit")
  const [editing, setEditing] = useState<string | null>(null) // a service id, or "new"
  const list = useListServiceTypes({ includeInactive: canEdit })
  const rows = list.data?.data ?? []
  const edited = rows.find((s) => s.id === editing)
  const today = isoDate(new Date())

  return (
    <div>
      <PageHeader title={tr("Services and rates")} description={tr("The firm's services with standard time and price of today.")}>
        {canEdit && (
          <Button onClick={() => setEditing("new")}>
            <Plus /> {tr("New service")}
          </Button>
        )}
      </PageHeader>

      {editing === "new" && <NewService onDone={() => setEditing(null)} />}
      {edited && <EditService key={edited.id} service={edited} onDone={() => setEditing(null)} />}

      <ErrorText>{list.error ? errorMessage(list.error) : null}</ErrorText>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>{tr("Service")}</TableHead>
            <TableHead>{tr("Basis")}</TableHead>
            <TableHead>{tr("Standard time")}</TableHead>
            <TableHead>{tr("Hourly rate")}</TableHead>
            <TableHead>{tr("Standard fee")}</TableHead>
            {canEdit && <TableHead />}
          </TableRow>
        </TableHeader>
        <TableBody>
          {rows.map((s) => (
            <TableRow key={s.id}>
              <TableCell>
                {s.name} {!s.isActive && <Badge>{tr("inactive")}</Badge>}
              </TableCell>
              <TableCell>
                {s.isInternal ? (
                  <Badge>{tr("internal")}</Badge>
                ) : (
                  <Badge tone={s.chargeBasis === ChargeBasis.Hourly ? "amber" : "blue"}>{chargeBasisLabel(s.chargeBasis)}</Badge>
                )}
              </TableCell>
              <TableCell>{formatMinutes(s.standardMinutes)}</TableCell>
              <TableCell>{formatMoney(s.hourlyRate)}</TableCell>
              <TableCell>
                {formatMoney(s.fixedFee)} {s.feeOncePerDossier && <Badge>{tr("once per dossier")}</Badge>} {s.prices.some((p) => p.validFrom > today) && <Badge tone="blue">{tr("change planned")}</Badge>}
              </TableCell>
              {canEdit && (
                <TableCell className="text-right">
                  <Button variant="ghost" size="sm" onClick={() => setEditing(s.id)}>
                    {tr("Edit")}
                  </Button>
                </TableCell>
              )}
            </TableRow>
          ))}
          {!list.isPending && rows.length === 0 && (
            <TableRow>
              <TableCell colSpan={6} className="text-center text-muted-foreground">
                {tr("No services yet.")}
              </TableCell>
            </TableRow>
          )}
        </TableBody>
      </Table>
    </div>
  )
}

export default ServiceTypesView

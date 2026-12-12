import { useState } from "react"
import { useForm, useWatch } from "react-hook-form"
import { useQueryClient } from "@tanstack/react-query"
import { Plus } from "lucide-react"
import {
  getListServiceTypesQueryKey,
  useCreateServiceType,
  useListServiceTypes,
  useUpdateServiceType,
} from "@/api/generated/endpoints/service-types/service-types"
import { CreateServiceTypeBody } from "@/api/generated/zod/service-types/service-types.zod"
import { ChargeBasis, type ServiceTypeRequest, type ServiceTypeResponse } from "@/api/generated/model"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card"
import { Badge, ErrorText, Field, PageHeader, Select } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table"
import { useAuth } from "@/context/AuthContext"
import { errorMessage, formatMinutes, formatMoney, payloadResolver, toNumberOrNull } from "@/lib/forms"
import { constrain, rules } from "@/lib/inputRules"
import { can } from "@/lib/roles"

interface ServiceTypeForm {
  name: string
  standardMinutes: string
  chargeBasis: ChargeBasis
  hourlyRate: string
  fixedFee: string
  isInternal: boolean
  isActive: boolean
}

const toForm = (s?: ServiceTypeResponse): ServiceTypeForm => ({
  name: s?.name ?? "",
  standardMinutes: String(s?.standardMinutes ?? 60),
  chargeBasis: s?.chargeBasis ?? ChargeBasis.Standard,
  hourlyRate: s?.hourlyRate?.toString() ?? "",
  fixedFee: s?.fixedFee?.toString() ?? "",
  isInternal: s?.isInternal ?? false,
  isActive: s?.isActive ?? true,
})

const ServiceTypeEditor: React.FC<{ serviceType?: ServiceTypeResponse; onDone: () => void }> = ({
  serviceType,
  onDone,
}) => {
  const queryClient = useQueryClient()
  const create = useCreateServiceType()
  const update = useUpdateServiceType()
  const mutation = serviceType ? update : create

  const form = useForm<ServiceTypeForm, unknown, ServiceTypeRequest>({
    defaultValues: toForm(serviceType),
    resolver: payloadResolver(CreateServiceTypeBody, (v: ServiceTypeForm) => ({
      name: v.name.trim(),
      standardMinutes: Number(v.standardMinutes),
      chargeBasis: v.chargeBasis,
      hourlyRate: v.isInternal ? null : toNumberOrNull(v.hourlyRate),
      fixedFee: v.isInternal ? null : toNumberOrNull(v.fixedFee),
      isInternal: v.isInternal,
      isActive: v.isActive,
    })),
  })
  const { errors } = form.formState
  const internal = useWatch({ control: form.control, name: "isInternal" })

  const submit = form.handleSubmit(async (body) => {
    if (serviceType) await update.mutateAsync({ id: serviceType.id, data: body })
    else await create.mutateAsync({ data: body })
    await queryClient.invalidateQueries({ queryKey: getListServiceTypesQueryKey() })
    onDone()
  })

  return (
    <Card className="mb-6">
      <CardHeader>
        <CardTitle>{serviceType ? `Edit ${serviceType.name}` : "New service"}</CardTitle>
      </CardHeader>
      <CardContent>
        <form onSubmit={submit} className="grid gap-4 md:grid-cols-3" noValidate>
          <Field label="Name" error={errors.name?.message} className="md:col-span-2">
            <Input {...constrain(form.register("name"), rules.line(200))} placeholder="IB-aangifte" autoComplete="off" />
          </Field>
          <label className="flex items-center gap-2 text-sm md:col-span-3">
            <input type="checkbox" {...form.register("isInternal")} />
            Internal category (training, office work, sales…): not billed, not used on client dossiers
          </label>
          <Field label="Charge basis" error={errors.chargeBasis?.message}>
            <Select {...form.register("chargeBasis")} disabled={internal}>
              <option value={ChargeBasis.Standard}>Standard (fixed fee or standard time)</option>
              <option value={ChargeBasis.Hourly}>Hourly (actual time)</option>
            </Select>
          </Field>
          <Field label="Standard time (minutes)" error={errors.standardMinutes?.message}>
            <Input {...constrain(form.register("standardMinutes"), rules.digits(5))} autoComplete="off" />
          </Field>
          <Field label="Hourly rate (€)" error={errors.hourlyRate?.message}>
            <Input {...constrain(form.register("hourlyRate"), rules.money(5))} placeholder="125.00" disabled={internal} autoComplete="off" />
          </Field>
          <Field label="Fixed fee (€)" error={errors.fixedFee?.message}>
            <Input {...constrain(form.register("fixedFee"), rules.money(7))} placeholder="450.00" disabled={internal} autoComplete="off" />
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

const ServiceTypesView: React.FC = () => {
  const { user } = useAuth()
  const canEdit = can(user, "ServicesEdit")
  const [editing, setEditing] = useState<ServiceTypeResponse | "new" | null>(null)
  const list = useListServiceTypes({ includeInactive: canEdit })
  const rows = list.data?.data ?? []

  return (
    <div>
      <PageHeader title="Services" description="The firm's services with standard time and price.">
        {canEdit && (
          <Button onClick={() => setEditing("new")}>
            <Plus /> New service
          </Button>
        )}
      </PageHeader>

      {editing && (
        <ServiceTypeEditor
          key={editing === "new" ? "new" : editing.id}
          serviceType={editing === "new" ? undefined : editing}
          onDone={() => setEditing(null)}
        />
      )}

      <ErrorText>{list.error ? errorMessage(list.error) : null}</ErrorText>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>Service</TableHead>
            <TableHead>Basis</TableHead>
            <TableHead>Standard time</TableHead>
            <TableHead>Hourly rate</TableHead>
            <TableHead>Fixed fee</TableHead>
            {canEdit && <TableHead />}
          </TableRow>
        </TableHeader>
        <TableBody>
          {rows.map((s) => (
            <TableRow key={s.id}>
              <TableCell>
                {s.name} {!s.isActive && <Badge>inactive</Badge>}
              </TableCell>
              <TableCell>
                {s.isInternal ? (
                  <Badge>internal</Badge>
                ) : (
                  <Badge tone={s.chargeBasis === ChargeBasis.Hourly ? "amber" : "blue"}>{s.chargeBasis}</Badge>
                )}
              </TableCell>
              <TableCell>{formatMinutes(s.standardMinutes)}</TableCell>
              <TableCell>{formatMoney(s.hourlyRate)}</TableCell>
              <TableCell>{formatMoney(s.fixedFee)}</TableCell>
              {canEdit && (
                <TableCell className="text-right">
                  <Button variant="ghost" size="sm" onClick={() => setEditing(s)}>
                    Edit
                  </Button>
                </TableCell>
              )}
            </TableRow>
          ))}
          {!list.isPending && rows.length === 0 && (
            <TableRow>
              <TableCell colSpan={6} className="text-center text-muted-foreground">
                No services yet.
              </TableCell>
            </TableRow>
          )}
        </TableBody>
      </Table>
    </div>
  )
}

export default ServiceTypesView

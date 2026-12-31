import type React from "react"
import { useMemo, useState } from "react"
import { Link } from "react-router"
import { useForm, useWatch } from "react-hook-form"
import { useQueryClient } from "@tanstack/react-query"
import { Plus } from "lucide-react"
import { getListFirmDevicesQueryKey } from "@/api/generated/endpoints/devices/devices"
import { getListTeamsQueryKey, useListTeams } from "@/api/generated/endpoints/teams/teams"
import {
  getListColleaguesQueryKey,
  getListUsersQueryKey,
  useDeactivateUser,
  useInviteUser,
  useListUsers,
  useReactivateUser,
  useResetUserMfa,
  useSaveUser,
} from "@/api/generated/endpoints/users/users"
import { SaveUserBody } from "@/api/generated/zod/users/users.zod"
import { UserRole, type InvitationResponse, type UserRequest, type UserResponse } from "@/api/generated/model"
import { Button } from "@/components/ui/button"
import { ShowMore } from "@/components/ui/show-more"
import { useShowMore } from "@/lib/showMore"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { CopyButton } from "@/components/ui/copy-button"
import { Badge, ErrorText, Field, PageHeader, Select } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table"
import { useAuth } from "@/context/AuthContext"
import { errorMessage, formatDay, formatTime, payloadResolver } from "@/lib/forms"
import { constrain, rules } from "@/lib/inputRules"
import { invitationLink } from "@/lib/invitation"
import { canLead, roleInfo, roleLabel } from "@/lib/roles"
import { tr } from "@/lib/i18n"

const useRefresh = () => {
  const queryClient = useQueryClient()
  return () =>
    Promise.all(
      [getListUsersQueryKey(), getListColleaguesQueryKey(), getListTeamsQueryKey(), getListFirmDevicesQueryKey()].map(
        (queryKey) => queryClient.invalidateQueries({ queryKey }),
      ),
    )
}

interface PersonForm {
  email: string
  displayName: string
  roles: UserRole[]
}

interface PersonEditorProps {
  /** Left out for a new person. */
  person?: UserResponse
  people: UserResponse[]
  isMe: boolean
  /** Names of the teams this person leads. */
  leads: string[]
  onSaved: (person: UserResponse) => void
  onCancel: () => void
}

const PersonEditor: React.FC<PersonEditorProps> = ({ person, people, isMe, leads, onSaved, onCancel }) => {
  const save = useSaveUser()
  const refresh = useRefresh()
  const form = useForm<PersonForm, unknown, UserRequest>({
    defaultValues: {
      email: person?.email ?? "",
      displayName: person?.displayName ?? "",
      roles: person?.roles ?? [UserRole.Consultant],
    },
    resolver: payloadResolver(SaveUserBody, (v: PersonForm) => ({
      email: v.email.trim(),
      displayName: v.displayName.trim(),
      roles: v.roles,
    })),
  })
  const { errors } = form.formState
  const roles = useWatch({ control: form.control, name: "roles" })
  const losesLead = leads.length > 0 && !canLead(roles)

  const submit = form.handleSubmit(async (body) => {
    // The API saves by address: without this, "Invite" would change someone who is already here.
    if (!person && people.some((p) => p.email.toLowerCase() === body.email.toLowerCase())) {
      form.setError("email", { message: tr("This person is already in the list. Change them there.") })
      return
    }
    try {
      const saved = await save.mutateAsync({ data: body })
      await refresh()
      onSaved(saved.data)
    } catch {
      /* shown below */
    }
  })

  return (
    <Card className="mb-6">
      <CardHeader>
        <CardTitle>{person ? tr("Edit {0}", person.displayName) : tr("Invite a person")}</CardTitle>
        {!person && (
          <CardDescription>
            {tr("You get a link to pass on. They choose their own password and connect an authenticator app.")}
          </CardDescription>
        )}
      </CardHeader>
      <CardContent>
        <form onSubmit={submit} className="grid gap-4 md:grid-cols-2" noValidate>
          <Field label={tr("First and last name")} error={errors.displayName?.message}>
            <Input {...constrain(form.register("displayName"), rules.line(100))} autoComplete="off" />
          </Field>
          <Field label={tr("Work e-mail")} error={errors.email?.message}>
            <Input
              {...constrain(form.register("email"), rules.email())}
              readOnly={!!person}
              className={person ? "bg-muted" : undefined}
              autoComplete="off"
            />
          </Field>
          <fieldset className="grid gap-2 md:col-span-2" disabled={isMe}>
            <legend className="mb-1 text-sm font-medium">{tr("Roles")}</legend>
            {roleInfo.map(({ role, label, adds }) => (
              <label key={role} className="flex items-start gap-2 text-sm">
                <input
                  type="checkbox"
                  className="mt-1"
                  checked={roles.includes(role)}
                  onChange={(e) =>
                    form.setValue("roles", e.target.checked ? [...roles, role] : roles.filter((r) => r !== role))
                  }
                />
                <span>
                  <span className="font-medium">{label}</span>
                  <span className="text-muted-foreground">: {adds}</span>
                </span>
              </label>
            ))}
            {roles.length === 0 && <span className="text-xs text-destructive">{tr("Choose at least one role.")}</span>}
            {isMe && (
              <span className="text-sm text-muted-foreground">{tr("You cannot change your own roles. Ask another admin.")}</span>
            )}
            {losesLead && <span className="text-sm text-amber-800">{tr("They will no longer lead {0}.", leads.join(", "))}</span>}
            {person && !isMe && (
              <span className="text-sm text-muted-foreground">{tr("Changing roles signs them out everywhere.")}</span>
            )}
          </fieldset>
          <div className="flex flex-wrap items-center justify-end gap-2 md:col-span-2">
            <ErrorText>{save.error ? errorMessage(save.error) : null}</ErrorText>
            <Button type="button" variant="outline" onClick={onCancel}>
              {tr("Cancel")}
            </Button>
            <Button type="submit" disabled={form.formState.isSubmitting || roles.length === 0}>
              {person ? tr("Save") : tr("Invite")}
            </Button>
          </div>
        </form>
      </CardContent>
    </Card>
  )
}

/** The invitation link, shown once. Whoever has it can set the password, so it goes to that person only. */
const InvitationCard: React.FC<{ name: string; invitation: InvitationResponse; needsTeam: boolean; onClose: () => void }> = ({
  name,
  invitation,
  needsTeam,
  onClose,
}) => {
  const link = invitationLink(invitation)
  return (
    <Card className="mb-6">
      <CardHeader>
        <CardTitle>{tr("Invitation for {0}", name)}</CardTitle>
        <CardDescription>
          {tr("Give this link to {0} and to nobody else: whoever opens it first sets the password. It works once, until {1}, and is shown only now.", name, formatTime(invitation.expiresAt))}
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3">
        <p className="break-all rounded-md border bg-gray-50 p-3 font-mono text-xs">{link}</p>
        <div className="flex gap-2">
          <CopyButton text={link} label={tr("Copy link")} />
          <Button variant="ghost" onClick={onClose}>
            {tr("Done")}
          </Button>
        </div>
        {needsTeam && (
          <p className="border-t pt-3 text-sm">
            {tr("Then put {0} in a team, so that a team lead can approve their time. This is possible before they accept. Copy the link first: it is gone when you leave this page.", name)}{" "}
            <Link to="/settings/teams" className="font-medium underline">
              {tr("Go to Teams")}
            </Link>
          </p>
        )}
      </CardContent>
    </Card>
  )
}

const PeopleView: React.FC = () => {
  const { user } = useAuth()
  const refresh = useRefresh()
  const list = useListUsers()
  const teams = useListTeams()
  const people = useMemo(() => list.data?.data ?? [], [list.data])

  const [editing, setEditing] = useState<UserResponse | "new" | null>(null)
  const [invited, setInvited] = useState<{ name: string; invitation: InvitationResponse; needsTeam: boolean } | null>(null)
  const [search, setSearch] = useState("")
  const [role, setRole] = useState("")
  const [team, setTeam] = useState("")
  const [showInactive, setShowInactive] = useState(false)

  const invite = useInviteUser()
  const mutation = { mutation: { onSuccess: refresh } }
  const deactivate = useDeactivateUser(mutation)
  const reactivate = useReactivateUser(mutation)
  const resetMfa = useResetUserMfa(mutation)
  const busy = invite.isPending || deactivate.isPending || reactivate.isPending || resetMfa.isPending
  const error =
    invite.error ?? deactivate.error ?? reactivate.error ?? resetMfa.error ?? list.error ?? teams.error

  const clearErrors = () => [invite, deactivate, reactivate, resetMfa].forEach((m) => m.reset())
  const act = (action: { mutate: (variables: { id: string }) => void }, p: UserResponse, question: string) => {
    if (!window.confirm(question)) return
    clearErrors()
    action.mutate({ id: p.id })
  }
  const sendInvitation = (p: UserResponse) => {
    clearErrors()
    setInvited(null)
    // Partners approve each other, and an admin alone keeps no time.
    const needsTeam = !p.roles.includes(UserRole.Partner) && p.roles.some((r) => r !== UserRole.Admin) && teamsOf(p.id).length === 0
    invite.mutate({ id: p.id }, { onSuccess: (r) => setInvited({ name: p.displayName, invitation: r.data, needsTeam }) })
  }

  const teamsOf = (id: string) => (teams.data?.data ?? []).filter((t) => t.members.some((m) => m.userId === id))
  const teamsLedBy = (id: string) => teamsOf(id).filter((t) => t.members.some((m) => m.userId === id && m.isLead))
  const query = search.trim().toLowerCase()
  const shown = people.filter(
    (p) =>
      (showInactive || p.isActive) &&
      `${p.displayName} ${p.email}`.toLowerCase().includes(query) &&
      (!role || p.roles.some((r) => r === role)) &&
      (!team || teamsOf(p.id).some((t) => t.id === team)),
  )
  const listed = useShowMore(shown, `${query} ${role} ${team} ${showInactive}`)

  return (
    <div>
      <PageHeader title={tr("People")} description={tr("Who can sign in, and what they may do.")}>
        <Button
          disabled={!list.data}
          onClick={() => {
            setInvited(null)
            setEditing("new")
          }}
        >
          <Plus /> {tr("Invite a person")}
        </Button>
      </PageHeader>

      {editing && (
        <PersonEditor
          key={editing === "new" ? "new" : editing.id}
          person={editing === "new" ? undefined : editing}
          people={people}
          isMe={editing !== "new" && editing.id === user?.id}
          leads={editing === "new" ? [] : teamsLedBy(editing.id).map((t) => t.name)}
          onCancel={() => setEditing(null)}
          onSaved={(saved) => {
            if (editing === "new") sendInvitation(saved)
            setEditing(null)
          }}
        />
      )}
      {invited && <InvitationCard {...invited} onClose={() => setInvited(null)} />}

      <div className="mb-4 flex flex-wrap items-center gap-3">
        <Input
          aria-label={tr("Search by name or e-mail")}
          placeholder={tr("Search by name or e-mail")}
          className="max-w-xs"
          {...constrain({ value: search, onChange: (e) => setSearch(e.target.value) }, rules.line(100))}
        />
        <Select aria-label={tr("Role")} className="w-44" value={role} onChange={(e) => setRole(e.target.value)}>
          <option value="">{tr("All roles")}</option>
          {roleInfo.map((r) => (
            <option key={r.role} value={r.role}>
              {r.label}
            </option>
          ))}
        </Select>
        <Select aria-label={tr("Team")} className="w-44" value={team} onChange={(e) => setTeam(e.target.value)}>
          <option value="">{tr("All teams")}</option>
          {(teams.data?.data ?? []).map((t) => (
            <option key={t.id} value={t.id}>
              {t.name}
            </option>
          ))}
        </Select>
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={showInactive} onChange={(e) => setShowInactive(e.target.checked)} /> {tr("Show deactivated")}
        </label>
      </div>

      <ErrorText>{error ? errorMessage(error) : null}</ErrorText>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>{tr("Name")}</TableHead>
            <TableHead>{tr("Roles")}</TableHead>
            <TableHead>{tr("Teams")}</TableHead>
            <TableHead>{tr("Sign-in")}</TableHead>
            <TableHead>{tr("Last signed in")}</TableHead>
            <TableHead />
          </TableRow>
        </TableHeader>
        <TableBody>
          {listed.visible.map((p) => (
            <TableRow key={p.id}>
              <TableCell>
                <div className="font-medium">
                  {p.displayName} {p.id === user?.id && <Badge tone="blue">{tr("you")}</Badge>}
                </div>
                <div className="text-muted-foreground">{p.email}</div>
              </TableCell>
              <TableCell>{p.roles.map(roleLabel).join(", ")}</TableCell>
              <TableCell>
                {teamsOf(p.id)
                  .map((t) => (teamsLedBy(p.id).includes(t) ? tr("{0} (lead)", t.name) : t.name))
                  .join(", ") || "—"}
              </TableCell>
              <TableCell>
                {!p.isActive ? (
                  <Badge tone="red">{tr("deactivated")}</Badge>
                ) : !p.hasPassword ? (
                  <Badge tone="amber">{tr("invited")}</Badge>
                ) : p.mfaEnabled ? (
                  <Badge tone="green">{tr("MFA on")}</Badge>
                ) : (
                  <Badge tone="amber">{tr("MFA not set up")}</Badge>
                )}
              </TableCell>
              <TableCell className="whitespace-nowrap">{formatDay(p.lastSignInOn)}</TableCell>
              <TableCell>
                <div className="flex flex-wrap justify-end gap-1">
                  {p.isActive && (
                    <Button variant="ghost" size="sm" aria-label={tr("Edit {0}", p.displayName)} onClick={() => setEditing(p)}>
                      {tr("Edit")}
                    </Button>
                  )}
                  {p.isActive && !p.hasPassword && (
                    <Button variant="ghost" size="sm" disabled={busy} onClick={() => sendInvitation(p)}>
                      {tr("New invitation")}
                    </Button>
                  )}
                  {p.isActive && p.mfaEnabled && p.id !== user?.id && (
                    <Button
                      variant="ghost"
                      size="sm"
                      disabled={busy}
                      onClick={() =>
                        act(
                          resetMfa,
                          p,
                          tr("Reset MFA for {0}? First make sure it is really them asking, for example by calling them. It removes their authenticator app, recovery codes and passkeys, and signs them out. They set up a new app after their next password.", p.displayName),
                        )
                      }
                    >
                      {tr("Reset MFA")}
                    </Button>
                  )}
                  {p.isActive && p.id !== user?.id && (
                    <Button
                      variant="ghost"
                      size="sm"
                      className="text-destructive"
                      disabled={busy}
                      onClick={() =>
                        act(
                          deactivate,
                          p,
                          tr("Deactivate {0}? They are signed out at once and their devices are revoked. Their time entries stay.", p.displayName),
                        )
                      }
                    >
                      {tr("Deactivate")}
                    </Button>
                  )}
                  {!p.isActive && (
                    <Button
                      variant="ghost"
                      size="sm"
                      disabled={busy}
                      onClick={() =>
                        act(
                          reactivate,
                          p,
                          tr("Let {0} sign in again? They get back their roles ({1}) and teams. Devices must be paired again.", p.displayName, p.roles.map(roleLabel).join(", ")),
                        )
                      }
                    >
                      {tr("Reactivate")}
                    </Button>
                  )}
                </div>
              </TableCell>
            </TableRow>
          ))}
          {list.data && shown.length === 0 && (
            <TableRow>
              <TableCell colSpan={6} className="text-center text-muted-foreground">
                {tr("Nobody matches.")}
              </TableCell>
            </TableRow>
          )}
        </TableBody>
      </Table>
      <ShowMore list={listed} />
    </div>
  )
}

export default PeopleView

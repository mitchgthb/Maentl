import type React from "react"
import { useState } from "react"
import { useQueryClient } from "@tanstack/react-query"
import { Plus, X } from "lucide-react"
import {
  getListTeamsQueryKey,
  useCreateTeam,
  useDeleteTeam,
  useListTeams,
  useUpdateTeam,
} from "@/api/generated/endpoints/teams/teams"
import { useListUsers } from "@/api/generated/endpoints/users/users"
import type { TeamResponse, UserResponse } from "@/api/generated/model"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { Combobox } from "@/components/ui/combobox"
import { Badge, ErrorText, Field, PageHeader } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { useAuth } from "@/context/AuthContext"
import { errorMessage } from "@/lib/forms"
import { constrain, rules } from "@/lib/inputRules"
import { canLead, roleLabel } from "@/lib/roles"
import { tr } from "@/lib/i18n"

interface Member {
  userId: string
  isLead: boolean
}

interface TeamEditorProps {
  /** Left out for a new team. */
  team?: TeamResponse
  people: UserResponse[]
  myId?: string
  onDone: () => void
}

const TeamEditor: React.FC<TeamEditorProps> = ({ team, people, myId, onDone }) => {
  const queryClient = useQueryClient()
  const create = useCreateTeam()
  const update = useUpdateTeam()
  const mutation = team ? update : create
  const [name, setName] = useState(team?.name ?? "")
  const [members, setMembers] = useState<Member[]>(
    team?.members.map(({ userId, isLead }) => ({ userId, isLead })) ?? [],
  )

  const byId = new Map(people.map((p) => [p.id, p]))
  // Nobody can add themselves, and who left cannot join.
  const free = people.filter((p) => p.isActive && p.id !== myId && !members.some((m) => m.userId === p.id))

  const submit = async (e: React.FormEvent) => {
    e.preventDefault()
    const data = { name: name.trim(), members }
    try {
      if (team) await update.mutateAsync({ id: team.id, data })
      else await create.mutateAsync({ data })
      await queryClient.invalidateQueries({ queryKey: getListTeamsQueryKey() })
      onDone()
    } catch {
      /* shown below */
    }
  }

  return (
    <Card className="mb-6">
      <CardHeader>
        <CardTitle>{team ? tr("Edit {0}", team.name) : tr("New team")}</CardTitle>
        <CardDescription>
          {tr("A lead sees and approves the confirmed time of the members. Only someone with the team lead or partner role can lead.")}
        </CardDescription>
      </CardHeader>
      <CardContent>
        <form onSubmit={submit} className="space-y-4">
          <Field label={tr("Name")} className="max-w-md">
            <Input
              {...constrain({ value: name, onChange: (e) => setName(e.target.value) }, rules.line(100))}
              autoComplete="off"
            />
          </Field>
          <Field label={tr("Add a person")} className="max-w-md">
            <Combobox
              value=""
              clearable={false}
              emptyLabel={tr("Type a name…")}
              options={free.map((p) => ({
                value: p.id,
                label: `${p.displayName} · ${p.email} · ${p.roles.map(roleLabel).join(", ")}`,
              }))}
              onChange={(userId) => userId && setMembers((list) => [...list, { userId, isLead: false }])}
            />
          </Field>
          <ul className="divide-y rounded-md border">
            {members.map((m) => {
              const person = byId.get(m.userId)
              const label = person?.displayName ?? tr("Unknown")
              return (
                <li key={m.userId} className="flex flex-wrap items-center gap-3 px-4 py-2 text-sm">
                  <span className="min-w-32 flex-1">
                    {label} {person && <span className="text-muted-foreground">{person.email}</span>}{" "}
                    {person && !person.isActive && <Badge tone="red">{tr("deactivated")}</Badge>}
                  </span>
                  <label className="flex items-center gap-2">
                    <input
                      type="checkbox"
                      checked={m.isLead}
                      disabled={!m.isLead && !canLead(person?.roles ?? [])}
                      onChange={(e) => {
                        const isLead = e.target.checked
                        setMembers((list) => list.map((x) => (x.userId === m.userId ? { ...x, isLead } : x)))
                      }}
                    />
                    {tr("Leads this team")}
                  </label>
                  <Button
                    type="button"
                    variant="ghost"
                    size="icon"
                    aria-label={tr("Take {0} out of the team", label)}
                    onClick={() => setMembers((list) => list.filter((x) => x.userId !== m.userId))}
                  >
                    <X />
                  </Button>
                </li>
              )
            })}
            {members.length === 0 && <li className="px-4 py-3 text-sm text-muted-foreground">{tr("Nobody yet.")}</li>}
          </ul>
          {members.length > 0 && !members.some((m) => m.isLead) && (
            <p className="text-sm text-amber-800">{tr("Without a lead, only a partner can approve this team's time.")}</p>
          )}
          <div className="flex flex-wrap items-center justify-end gap-2">
            <ErrorText>{mutation.error ? errorMessage(mutation.error) : null}</ErrorText>
            <Button type="button" variant="outline" onClick={onDone}>
              {tr("Cancel")}
            </Button>
            <Button type="submit" disabled={mutation.isPending || name.trim() === ""}>
              {tr("Save")}
            </Button>
          </div>
        </form>
      </CardContent>
    </Card>
  )
}

/** Teams decide whose time a lead sees. An admin cannot change a team they are in themselves. */
const TeamsView: React.FC = () => {
  const { user } = useAuth()
  const queryClient = useQueryClient()
  const teams = useListTeams()
  const users = useListUsers()
  const [editing, setEditing] = useState<TeamResponse | "new" | null>(null)
  const remove = useDeleteTeam({
    mutation: { onSuccess: () => queryClient.invalidateQueries({ queryKey: getListTeamsQueryKey() }) },
  })
  const error = remove.error ?? teams.error ?? users.error
  const list = teams.data?.data ?? []

  const confirmDelete = (team: TeamResponse) => {
    if (!window.confirm(tr("Delete the team \"{0}\"? Its leads no longer see the members' time.", team.name))) return
    setEditing(null)
    remove.mutate({ id: team.id })
  }

  return (
    <div>
      <PageHeader
        title={tr("Teams")}
        description={tr("Who leads whom. Leads see and approve the confirmed time of their teams, nothing else.")}
      >
        <Button onClick={() => setEditing("new")} disabled={!users.data}>
          <Plus /> {tr("New team")}
        </Button>
      </PageHeader>

      {editing && users.data && (
        <TeamEditor
          key={editing === "new" ? "new" : editing.id}
          team={editing === "new" ? undefined : editing}
          people={users.data.data}
          myId={user?.id}
          onDone={() => setEditing(null)}
        />
      )}

      <ErrorText>{error ? errorMessage(error) : null}</ErrorText>
      <div className="grid gap-4 lg:grid-cols-2">
        {list.map((team) => (
          <Card key={team.id}>
            <CardHeader className="flex flex-row flex-wrap items-center justify-between gap-2 space-y-0">
              <CardTitle className="text-lg">{team.name}</CardTitle>
              {team.members.some((m) => m.userId === user?.id) ? (
                <span className="text-sm text-muted-foreground">{tr("You are in this team: another admin changes it.")}</span>
              ) : (
                <div className="flex gap-1">
                  <Button
                    variant="ghost"
                    size="sm"
                    aria-label={tr("Edit {0}", team.name)}
                    disabled={!users.data}
                    onClick={() => setEditing(team)}
                  >
                    {tr("Edit")}
                  </Button>
                  <Button
                    variant="ghost"
                    size="sm"
                    className="text-destructive"
                    aria-label={tr("Delete {0}", team.name)}
                    disabled={remove.isPending}
                    onClick={() => confirmDelete(team)}
                  >
                    {tr("Delete")}
                  </Button>
                </div>
              )}
            </CardHeader>
            <CardContent>
              <ul className="space-y-1 text-sm">
                {team.members.map((m) => (
                  <li key={m.userId} className="flex items-center gap-2">
                    {m.displayName} {m.isLead && <Badge tone="blue">{tr("lead")}</Badge>}
                    {!m.isActive && <Badge tone="red">{tr("deactivated")}</Badge>}
                  </li>
                ))}
                {team.members.length === 0 && <li className="text-muted-foreground">{tr("Nobody yet.")}</li>}
              </ul>
            </CardContent>
          </Card>
        ))}
      </div>
      {teams.data && list.length === 0 && (
        <p className="text-sm text-muted-foreground">{tr("No teams yet. Until there are, only partners can approve time.")}</p>
      )}
    </div>
  )
}

export default TeamsView

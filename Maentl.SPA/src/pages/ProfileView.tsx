import type React from "react"
import { Link } from "react-router"
import { Card, CardContent } from "@/components/ui/card"
import { ErrorText, PageHeader } from "@/components/ui/field"
import { useAuth } from "@/context/AuthContext"
import { errorMessage } from "@/lib/forms"
import { useMyData } from "@/lib/myData"
import { can, roleInfo } from "@/lib/roles"
import { tr } from "@/lib/i18n"

const Row: React.FC<{ label: string; children: React.ReactNode }> = ({ label, children }) => (
  <div className="grid gap-1 py-3 sm:grid-cols-[10rem_1fr]">
    <dt className="font-medium">{label}</dt>
    <dd className="min-w-0 break-words">{children}</dd>
  </div>
)

/** Who Midiora thinks you are. Read only: a firm admin keeps names, roles and teams. */
const ProfileView: React.FC = () => {
  const { user } = useAuth()
  const query = useMyData()
  const data = query.data?.data
  if (!user) return null

  const approvers = data?.viewers.filter((v) => v.approves).map((v) => v.name) ?? []
  return (
    <div className="max-w-3xl">
      <PageHeader title={tr("Profile")} description={tr("How your firm set you up in Midiora.")} />
      <ErrorText>{query.error ? errorMessage(query.error) : null}</ErrorText>
      <Card>
        <CardContent className="pt-6">
          <dl className="divide-y text-sm">
            <Row label={tr("Name")}>{user.name}</Row>
            <Row label={tr("Email")}>{user.email}</Row>
            <Row label={tr("What you may do")}>
              <ul className="space-y-1">
                {roleInfo
                  .filter((r) => user.roles.includes(r.role))
                  .map((r) => (
                    <li key={r.role}>
                      <span className="font-medium">{r.label}</span>: {r.adds}
                    </li>
                  ))}
              </ul>
            </Row>
            {data && <Row label={tr("Teams")}>{data.teams.map((t) => (t.leads ? tr("{0} (you lead it)", t.name) : t.name)).join(", ") || tr("You are not in a team.")}</Row>}
            {data && can(user, "OwnWork") && (
              <Row label={tr("Approves your time")}>
                {approvers.join(", ") || tr("Nobody yet.")}{" "}
                <Link className="underline" to="/account/data">
                  {tr("See who can see it")}
                </Link>
              </Row>
            )}
          </dl>
        </CardContent>
      </Card>
      <p className="mt-4 text-sm text-muted-foreground">{tr("Something wrong here? A firm admin can change your name, roles and teams.")}</p>
    </div>
  )
}

export default ProfileView

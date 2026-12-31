import { useState, type FormEvent } from "react"
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"
import { Loader2, Plus } from "lucide-react"
import { KeyIcon, SmartphoneIcon } from "@/components/icons"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { Badge, ErrorText, PageHeader } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { formatDay } from "@/lib/forms"
import { constrain, rules } from "@/lib/inputRules"
import { passkeysSupported } from "@/lib/passkeys"
import { addPasskey, listPasskeys, removePasskey, type Passkey } from "@/services/authService"
import { tr } from "@/lib/i18n"

const message = (error: Error | null) => error?.message ?? null

/** How you sign in: the authenticator app, and passkeys as the quicker and safer way. */
const SecurityView: React.FC = () => {
  const queryClient = useQueryClient()
  const [name, setName] = useState("")
  const passkeys = useQuery({ queryKey: ["passkeys"], queryFn: listPasskeys })
  const changed = async () => {
    await queryClient.invalidateQueries({ queryKey: ["passkeys"] })
    await queryClient.invalidateQueries({ queryKey: ["session"] }) // whether the other dialogs offer a passkey
  }
  const add = useMutation({
    mutationFn: addPasskey,
    onSuccess: async () => {
      setName("")
      await changed()
    },
  })
  const remove = useMutation({ mutationFn: removePasskey, onSuccess: changed })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    remove.reset()
    add.mutate(name.trim())
  }
  const confirmRemove = (p: Passkey) => {
    if (window.confirm(tr("Remove the passkey \"{0}\"? You can no longer sign in with it.", p.name))) {
      add.reset()
      remove.mutate(p.id)
    }
  }

  return (
    <div className="max-w-3xl">
      <PageHeader title={tr("Security")} description={tr("How you sign in to Midiora.")} />
      <Card>
        <CardHeader>
          <CardTitle>{tr("Passkeys")}</CardTitle>
          <CardDescription>
            {tr("Sign in with your fingerprint, face or PIN instead of a password and a code. A passkey works only on the real Midiora site, so a fake one cannot steal it.")}
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-4">
          <ul className="divide-y rounded-md border">
            {passkeys.data?.map((p) => (
              <li key={p.id} className="flex flex-wrap items-center gap-3 px-4 py-3 text-sm">
                <KeyIcon className="h-4 w-4 shrink-0" />
                <span className="min-w-32 flex-1 break-words font-medium">{p.name}</span>
                <span className="text-muted-foreground">{tr("added {0}", formatDay(p.createdAt))}</span>
                <Button size="sm" variant="outline" disabled={remove.isPending} onClick={() => confirmRemove(p)}>
                  {tr("Remove")}
                </Button>
              </li>
            ))}
            {passkeys.data?.length === 0 && <li className="px-4 py-3 text-sm text-muted-foreground">{tr("No passkeys yet.")}</li>}
            {passkeys.isPending && <li className="px-4 py-3 text-sm text-muted-foreground">{tr("Loading…")}</li>}
          </ul>

          {passkeysSupported() ? (
            <form onSubmit={submit} className="flex flex-wrap items-end gap-3">
              <label className="min-w-48 flex-1 space-y-1 text-sm font-medium">
                <span>{tr("Name of the new passkey")}</span>
                <Input placeholder={tr("Office laptop")} {...constrain({ value: name, onChange: (e) => setName(e.target.value) }, rules.line(100))} />
              </label>
              <Button type="submit" disabled={add.isPending || name.trim() === ""}>
                {add.isPending ? <Loader2 className="animate-spin" /> : <Plus />} {tr("Add a passkey")}
              </Button>
            </form>
          ) : (
            <p className="text-sm text-muted-foreground">{tr("This browser does not support passkeys.")}</p>
          )}
          <ErrorText>{message(passkeys.error) ?? message(add.error) ?? message(remove.error)}</ErrorText>
        </CardContent>
      </Card>

      <Card className="mt-6">
        <CardHeader>
          <CardTitle className="flex items-center gap-2">
            <SmartphoneIcon className="h-5 w-5" /> {tr("Authenticator app")} <Badge tone="green">{tr("on")}</Badge>
          </CardTitle>
          <CardDescription>{tr("Always stays on. It is also your way in when you do not have your passkey with you.")}</CardDescription>
        </CardHeader>
      </Card>
    </div>
  )
}

export default SecurityView

import { useState, type FormEvent } from "react"
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query"
import { KeyRound, Loader2, Plus, Smartphone } from "lucide-react"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { Badge, ErrorText, PageHeader } from "@/components/ui/field"
import { Input } from "@/components/ui/input"
import { constrain, rules } from "@/lib/inputRules"
import { passkeysSupported } from "@/lib/passkeys"
import { addPasskey, listPasskeys, removePasskey, type Passkey } from "@/services/authService"

const formatDate = (value: string) => new Intl.DateTimeFormat("nl-NL", { dateStyle: "medium" }).format(new Date(value))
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
    if (window.confirm(`Remove the passkey "${p.name}"? You can no longer sign in with it.`)) {
      add.reset()
      remove.mutate(p.id)
    }
  }

  return (
    <div className="max-w-3xl">
      <PageHeader title="Security" description="How you sign in to TaxFlow." />
      <Card>
        <CardHeader>
          <CardTitle>Passkeys</CardTitle>
          <CardDescription>
            Sign in with your fingerprint, face or PIN instead of a password and a code. A passkey works only on the real
            TaxFlow site, so a fake one cannot steal it.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-4">
          <ul className="divide-y rounded-md border">
            {passkeys.data?.map((p) => (
              <li key={p.id} className="flex flex-wrap items-center gap-3 px-4 py-3 text-sm">
                <KeyRound className="h-4 w-4 shrink-0" />
                <span className="min-w-32 flex-1 break-words font-medium">{p.name}</span>
                <span className="text-muted-foreground">added {formatDate(p.createdAt)}</span>
                <Button size="sm" variant="outline" disabled={remove.isPending} onClick={() => confirmRemove(p)}>
                  Remove
                </Button>
              </li>
            ))}
            {passkeys.data?.length === 0 && <li className="px-4 py-3 text-sm text-muted-foreground">No passkeys yet.</li>}
            {passkeys.isPending && <li className="px-4 py-3 text-sm text-muted-foreground">Loading…</li>}
          </ul>

          {passkeysSupported() ? (
            <form onSubmit={submit} className="flex flex-wrap items-end gap-3">
              <label className="min-w-48 flex-1 space-y-1 text-sm font-medium">
                <span>Name of the new passkey</span>
                <Input placeholder="Office laptop" {...constrain({ value: name, onChange: (e) => setName(e.target.value) }, rules.line(100))} />
              </label>
              <Button type="submit" disabled={add.isPending || name.trim() === ""}>
                {add.isPending ? <Loader2 className="animate-spin" /> : <Plus />} Add a passkey
              </Button>
            </form>
          ) : (
            <p className="text-sm text-muted-foreground">This browser does not support passkeys.</p>
          )}
          <ErrorText>{message(passkeys.error) ?? message(add.error) ?? message(remove.error)}</ErrorText>
        </CardContent>
      </Card>

      <Card className="mt-6">
        <CardHeader>
          <CardTitle className="flex items-center gap-2">
            <Smartphone className="h-5 w-5" /> Authenticator app <Badge tone="green">on</Badge>
          </CardTitle>
          <CardDescription>Always stays on. It is also your way in when you do not have your passkey with you.</CardDescription>
        </CardHeader>
      </Card>
    </div>
  )
}

export default SecurityView

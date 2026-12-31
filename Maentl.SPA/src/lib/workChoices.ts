import { useEffect, useMemo, useRef, useState } from "react"
import { keepPreviousData } from "@tanstack/react-query"
import { useListClients } from "@/api/generated/endpoints/clients/clients"
import { useListDossiers } from "@/api/generated/endpoints/dossiers/dossiers"
import { useListServiceTypes } from "@/api/generated/endpoints/service-types/service-types"
import { DossierStatus, type DossierResponse } from "@/api/generated/model"
import type { ComboOption } from "@/components/ui/combobox"
import { tr } from "./i18n.ts"

/**
 * What time can be booked on, for a type-to-search picker: client dossiers ("d:<id>") and internal
 * categories ("i:<id>"). The API returns at most 1000 dossiers, so what the user types is searched
 * on the server too; with thousands of clients the right one is still found.
 * With a client, that client's dossiers come first. `openOnly` leaves out filed and closed dossiers.
 */
export function useWorkChoices({ clientId, clientName, openOnly = false }: { clientId?: string | null; clientName?: string | null; openOnly?: boolean } = {}) {
  const [search, setSearch] = useState("")
  const dossiers = useListDossiers(search ? { search } : undefined, { query: { placeholderData: keepPreviousData } })
  const ofClient = useListDossiers({ clientId: clientId ?? undefined }, { query: { enabled: !!clientId } })
  const services = useListServiceTypes()

  // Dossiers seen in any search, so a picked one is still known after the next search.
  const seen = useRef(new Map<string, DossierResponse>())
  useEffect(() => {
    for (const d of [...(ofClient.data?.data ?? []), ...(dossiers.data?.data ?? [])]) seen.current.set(d.id, d)
  }, [dossiers.data, ofClient.data])

  const options = useMemo<ComboOption[]>(() => {
    const open = (d: DossierResponse) => !openOnly || (d.status !== DossierStatus.Filed && d.status !== DossierStatus.Closed)
    const own = clientId ? (ofClient.data?.data ?? []).filter(open) : []
    const ownIds = new Set(own.map((d) => d.id))
    const dossier = (d: DossierResponse, group: string): ComboOption => ({
      value: `d:${d.id}`,
      label: d.title,
      hint: d.clientNumber,
      group,
    })
    return [
      ...own.map((d) => dossier(d, tr("Dossiers of {0}", clientName ?? tr("this client")))),
      ...(dossiers.data?.data ?? [])
        .filter((d) => open(d) && !ownIds.has(d.id))
        .map((d) => dossier(d, own.length > 0 ? tr("Other dossiers") : tr("Client dossiers"))),
      ...(services.data?.data ?? [])
        .filter((s) => s.isInternal)
        .map((s) => ({ value: `i:${s.id}`, label: s.name, group: tr("Internal (not billed)") })),
    ]
  }, [clientId, clientName, openOnly, ofClient.data, dossiers.data, services.data])

  return {
    options,
    onSearch: setSearch,
    loading: dossiers.isFetching,
    ready: !dossiers.isPending && !services.isPending,
    /** A dossier the picker has listed, by id. */
    dossier: (id: string) => seen.current.get(id) ?? dossiers.data?.data.find((d) => d.id === id),
  }
}

/** Clients for a type-to-search picker ("1043 Jansen BV"), searched on the server (it returns at most 500). */
export function useClientChoices() {
  const [search, setSearch] = useState("")
  const clients = useListClients(search ? { search } : undefined, { query: { placeholderData: keepPreviousData } })
  const options = useMemo<ComboOption[]>(
    () => (clients.data?.data ?? []).map((c) => ({ value: c.id, label: c.name, hint: c.clientNumber })),
    [clients.data],
  )
  return { options, onSearch: setSearch, loading: clients.isFetching }
}

import type React from "react"
import { useState } from "react"
import { useQueryClient } from "@tanstack/react-query"
import {
  getListFirmDevicesQueryKey,
  getListMyDevicesQueryKey,
  useListFirmDevices,
  useRevokeFirmDevice,
} from "@/api/generated/endpoints/devices/devices"
import type { DeviceResponse } from "@/api/generated/model"
import { DeviceTable } from "@/components/DeviceTable"
import { ErrorText, PageHeader } from "@/components/ui/field"
import { ShowMore } from "@/components/ui/show-more"
import { useShowMore } from "@/lib/showMore"
import { Input } from "@/components/ui/input"
import { errorMessage } from "@/lib/forms"
import { constrain, rules } from "@/lib/inputRules"
import { tr } from "@/lib/i18n"

/** Every device in the firm: whose it is and when it was last seen, never what it captured. */
const FirmDevicesView: React.FC = () => {
  const queryClient = useQueryClient()
  const [search, setSearch] = useState("")
  const [showRevoked, setShowRevoked] = useState(false)
  const firm = useListFirmDevices()
  const revoke = useRevokeFirmDevice({
    mutation: {
      onSuccess: async () => {
        await queryClient.invalidateQueries({ queryKey: getListFirmDevicesQueryKey() })
        await queryClient.invalidateQueries({ queryKey: getListMyDevicesQueryKey() })
      },
    },
  })

  const query = search.trim().toLowerCase()
  const devices = (firm.data?.data ?? []).filter(
    (d) => (showRevoked || !d.revokedAt) && `${d.userName ?? ""} ${d.name}`.toLowerCase().includes(query),
  )
  const shown = useShowMore(devices, `${query} ${showRevoked}`)
  const confirmRevoke = (d: DeviceResponse) => {
    if (window.confirm(tr("Revoke \"{0}\" of {1}? It stops sending activity at once and must be paired again.", d.name, d.userName ?? tr("this person"))))
      revoke.mutate({ id: d.id })
  }

  return (
    <div>
      <PageHeader
        title={tr("Firm devices")}
        description={tr("The desktop apps and browser extensions paired in your firm. What they record is visible only to their owner.")}
      />
      <div className="mb-4 flex flex-wrap items-center gap-4">
        <Input
          aria-label={tr("Search by person or device")}
          placeholder={tr("Search by person or device")}
          className="max-w-xs"
          {...constrain({ value: search, onChange: (e) => setSearch(e.target.value) }, rules.line(100))}
        />
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={showRevoked} onChange={(e) => setShowRevoked(e.target.checked)} /> {tr("Show revoked")}
        </label>
      </div>
      <ErrorText>{revoke.error ? errorMessage(revoke.error) : firm.error ? errorMessage(firm.error) : null}</ErrorText>
      {firm.data && (
        <>
          <DeviceTable devices={shown.visible} showOwner onRevoke={confirmRevoke} busy={revoke.isPending} />
          <ShowMore list={shown} />
        </>
      )}
    </div>
  )
}

export default FirmDevicesView

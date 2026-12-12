import type { InvitationResponse } from "@/api/generated/model"

/**
 * The link to pass on. The key is after the #: browsers never send that part to a server, so it does
 * not end up in logs.
 */
export const invitationLink = (invitation: InvitationResponse): string =>
  `${window.location.origin}/invitation#${invitation.userId}.${encodeURIComponent(invitation.token)}`

export const readInvitation = (hash: string): { userId: string; token: string } | null => {
  const found = /^#([0-9a-f-]{36})\.([A-Za-z0-9%_-]{20,4000})$/i.exec(hash)
  if (!found) return null
  try {
    return { userId: found[1], token: decodeURIComponent(found[2]) }
  } catch {
    return null
  }
}

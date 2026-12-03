import type { SessionUser } from "@/services/authService"

// Mirrors the server's "Manager" policy (Manager, Partner, Admin). UI only: the API decides.
const managerRoles = new Set(["Manager", "Partner", "Admin"])

export const isManager = (user: SessionUser | null): boolean => user?.roles.some((r) => managerRoles.has(r)) ?? false

export const isAdmin = (user: SessionUser | null): boolean => user?.roles.includes("Admin") ?? false

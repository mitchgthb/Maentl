import type React from "react"
import { useState } from "react"
import { NavLink } from "react-router"
import { ChartIcon, ChecklistIcon, FoldMenuIcon, GearIcon, InboxIcon, LedgerIcon, PeopleIcon, PocketWatchIcon, StampIcon, UnfoldMenuIcon, type Icon } from "@/components/icons"
import { useGetTimeTodo } from "@/api/generated/endpoints/time-entries/time-entries"
import { useAuth } from "@/context/AuthContext"
import { firmSettings, reports, tabsFor } from "@/lib/pages"
import { can } from "@/lib/roles"
import { cn } from "@/lib/utils"
import { stepsLeft } from "@/lib/setup"
import { useFirmSteps } from "@/lib/useSetup"
import { tr } from "@/lib/i18n"

interface NavItem {
  path: string
  label: string
  icon: Icon
}

/** How many things wait on a page, by its path. */
type Counts = Record<string, { count: number; what: string }>

const foldedKey = "midiora.menu-folded"

/** What someone chose in this browser. Without a choice: folded on a small screen. */
const startsFolded = (): boolean => {
  try {
    const stored = window.localStorage.getItem(foldedKey)
    if (stored === "yes" || stored === "no") return stored === "yes"
  } catch {
    // Storage is switched off.
  }
  return window.innerWidth < 1024
}

const item = "relative flex items-center gap-3 rounded-md py-2.5 text-base transition-colors focus-visible:outline-2 focus-visible:outline-white"

/** Folded: only the icons are seen. The names stay there for a screen reader, and as a hint under the mouse. */
const Links: React.FC<{ items: NavItem[]; folded: boolean; counts?: Counts }> = ({ items, folded, counts = {} }) =>
  items.map(({ path, label, icon: Icon }) => (
    <NavLink
      key={path}
      to={path}
      title={folded ? label : undefined}
      className={({ isActive }) =>
        cn(item, folded ? "justify-center" : "px-3", isActive ? "bg-white/20 font-medium text-white" : "text-blue-100 hover:bg-white/10 hover:text-white")
      }
    >
      <Icon className="h-5 w-5 shrink-0" />
      <span className={folded ? "sr-only" : undefined}>{label}</span>
      {counts[path]?.count > 0 && (
        <span className={cn("rounded-full bg-amber-100 text-xs font-medium text-amber-800", folded ? "absolute right-0 top-0 px-1.5" : "ml-auto px-2 py-0.5")}>
          {counts[path].count} <span className="sr-only">{counts[path].what}</span>
        </span>
      )}
    </NavLink>
  ))

/** Daily work only. Settings and reports are sections with tabs (lib/pages.ts); one's own account is behind the name at the top. */
const Sidebar: React.FC = () => {
  const { user } = useAuth()
  const works = can(user, "OwnWork")
  const has = (section: typeof reports) => tabsFor(section, (permission) => can(user, permission)).length > 0
  const todo = useGetTimeTodo({ query: { enabled: works, refetchInterval: 5 * 60_000 } }).data?.data

  const [folded, setFolded] = useState(startsFolded)
  const fold = () => {
    setFolded(!folded)
    try {
      window.localStorage.setItem(foldedKey, folded ? "no" : "yes")
    } catch {
      // Then only until the page is loaded again.
    }
  }

  const { steps } = useFirmSteps()
  const left = steps ? stepsLeft(steps) : 0

  const daily: NavItem[] = [
    // Only until the firm can work; the page itself stays reachable at its address.
    ...(left > 0 ? [{ path: "/setup", label: tr("Set up your firm"), icon: ChecklistIcon }] : []),
    ...(works
      ? [
          { path: "/inbox", label: tr("Inbox"), icon: InboxIcon },
          { path: "/time", label: tr("My time"), icon: PocketWatchIcon },
          { path: "/clients", label: tr("Clients"), icon: PeopleIcon },
          { path: "/dossiers", label: tr("Dossiers"), icon: LedgerIcon },
        ]
      : []),
    ...(can(user, "TimeApprove") ? [{ path: "/approvals", label: tr("Approvals"), icon: StampIcon }] : []),
    ...(has(reports) ? [{ path: reports.path, label: reports.title, icon: ChartIcon }] : []),
  ]

  return (
    <aside className={cn("sticky top-0 flex h-screen shrink-0 flex-col overflow-y-auto bg-brand", folded ? "w-18 p-3" : "w-fit min-w-52 max-w-72 p-3")}>
      {folded ? (
        <img src="/midiora-man-white.svg" alt="Midiora" className="mb-6 mt-5 h-14 w-auto self-center" />
      ) : (
        <img src="/midiora-logo-white.svg" alt="Midiora" width="1614" height="582" className="mb-6 ml-1 mt-5 h-14 w-auto self-start" />
      )}
      <nav aria-label={tr("Main")} className="flex flex-1 flex-col gap-1">
        <Links
          items={daily}
          folded={folded}
          counts={{
            "/setup": { count: left, what: left === 1 ? tr("step to do") : tr("steps to do") },
            "/time": { count: todo?.returned ?? 0, what: tr("returned") },
            "/approvals": { count: todo?.waiting ?? 0, what: tr("waiting for approval") },
          }}
        />
        {has(firmSettings) && (
          <div className="mt-auto border-t border-white/15 pt-3">
            <Links items={[{ path: firmSettings.path, label: firmSettings.title, icon: GearIcon }]} folded={folded} />
          </div>
        )}
      </nav>
      <button
        type="button"
        aria-expanded={!folded}
        title={folded ? tr("Unfold the menu") : undefined}
        onClick={fold}
        className={cn(item, "mt-2 text-blue-100 hover:bg-white/10 hover:text-white", folded ? "justify-center" : "px-3")}
      >
        {folded ? <UnfoldMenuIcon className="h-5 w-5 shrink-0" /> : <FoldMenuIcon className="h-5 w-5 shrink-0" />}
        <span className={folded ? "sr-only" : undefined}>{folded ? tr("Unfold the menu") : tr("Fold the menu")}</span>
      </button>
    </aside>
  )
}

export default Sidebar

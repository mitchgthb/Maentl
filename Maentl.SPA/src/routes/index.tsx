import type React from "react"
import { Routes, Route, Navigate, Outlet, useLocation } from "react-router"
import { Loader2 } from "lucide-react"
import AccuracyView from "@/pages/AccuracyView"
import InboxView from "@/pages/InboxView"
import TimeView from "@/pages/TimeView"
import DossiersView from "@/pages/DossiersView"
import ClientsView from "@/pages/ClientsView"
import ServiceTypesView from "@/pages/ServiceTypesView"
import ApprovalsView from "@/pages/ApprovalsView"
import TeamWeekView from "@/pages/TeamWeekView"
import FirmOverviewView from "@/pages/FirmOverviewView"
import ExportView from "@/pages/ExportView"
import DevicesView from "@/pages/DevicesView"
import PeopleView from "@/pages/PeopleView"
import TeamsView from "@/pages/TeamsView"
import FirmDevicesView from "@/pages/FirmDevicesView"
import FirmSettingsView from "@/pages/FirmSettingsView"
import AuditView from "@/pages/AuditView"
import InvitationView from "@/pages/InvitationView"
import LoginView from "@/pages/LoginView"
import MyDataView from "@/pages/MyDataView"
import PilotReportView from "@/pages/PilotReportView"
import SetupView from "@/pages/SetupView"
import SecurityView from "@/pages/SecurityView"
import ProfileView from "@/pages/ProfileView"
import FirmMicrosoft365Card from "@/components/FirmMicrosoft365Card"
import NoAccess from "@/components/NoAccess"
import SectionLayout from "@/components/SectionLayout"
import StepUpDialog from "@/components/StepUpDialog"
import Microsoft365View, { Microsoft365ApprovedView } from "@/pages/Microsoft365View"
import MfaSetupView from "@/pages/MfaSetupView"
import Sidebar from "@/components/Sidebar"
import Header from "@/components/Header"
import { useAuth } from "@/context/AuthContext"
import { account, firmSettings, moved, reports, tabsFor } from "@/lib/pages"
import { can, homePath, type Permission } from "@/lib/roles"
import { stepsLeft } from "@/lib/setup"
import { useFirmSteps } from "@/lib/useSetup"

// Signed-in pages. This guard is UX only: the API rejects every request without a
// valid, MFA-verified session regardless of what the browser shows.
const ProtectedLayout: React.FC = () => {
  const { isAuthenticated, isFullySignedIn, loading } = useAuth()
  const location = useLocation()

  if (loading) {
    return (
      <div className="flex min-h-screen items-center justify-center">
        <Loader2 className="h-6 w-6 animate-spin" />
      </div>
    )
  }
  if (!isAuthenticated) {
    return <Navigate to={`/login?returnUrl=${encodeURIComponent(location.pathname)}`} replace />
  }
  if (!isFullySignedIn) return <Navigate to="/mfa-setup" replace />

  return (
    <div className="flex min-h-screen bg-background">
      <Sidebar />
      <div className="flex min-h-screen min-w-0 flex-1 flex-col">
        <Header />
        <main className="flex-1 p-6">
          <Outlet />
        </main>
      </div>
      <StepUpDialog />
    </div>
  )
}

const Needs: React.FC<{ permission: Permission }> = ({ permission }) => (can(useAuth().user, permission) ? <Outlet /> : <NoAccess />)

/** An address from before the sections: goes on to the page's new place. */
const Moved: React.FC<{ to: string }> = ({ to }) => {
  const { search, hash } = useLocation()
  return <Navigate to={{ pathname: to, search, hash }} replace />
}

/** The price list. Who manages it finds it in the firm settings; everyone else reads it on its own page. */
const Services: React.FC = () => {
  const { user } = useAuth()
  const managed = tabsFor(firmSettings, (permission) => can(user, permission)).some((tab) => tab.path === "/settings/services")
  return managed ? <Moved to="/settings/services" /> : <ServiceTypesView />
}

/** Someone who only configures starts with setting up, as long as there is something left to do there. */
const Home: React.FC = () => {
  const { user } = useAuth()
  const { steps, loading } = useFirmSteps()
  if (can(user, "OwnWork")) return <Navigate to={homePath(user)} replace />
  if (loading) return null
  return <Navigate to={steps && stepsLeft(steps) > 0 ? "/setup" : homePath(user)} replace />
}

const Setup: React.FC = () => (useFirmSteps().allowed ? <SetupView /> : <NoAccess />)

const AppRoutes: React.FC = () => (
  <Routes>
    <Route path="/login" element={<LoginView />} />
    <Route path="/invitation" element={<InvitationView />} />
    <Route path="/mfa-setup" element={<MfaSetupView />} />
    <Route path="/microsoft365/approved" element={<Microsoft365ApprovedView />} />

    <Route element={<ProtectedLayout />}>
      <Route path="/" element={<Home />} />
      <Route element={<Needs permission="OwnWork" />}>
        <Route path="/inbox" element={<InboxView />} />
        <Route path="/time" element={<TimeView />} />
        <Route path="/microsoft365" element={<Microsoft365View />} />
      </Route>
      <Route element={<Needs permission="TimeApprove" />}>
        <Route path="/approvals" element={<ApprovalsView />} />
      </Route>
      <Route path="/setup" element={<Setup />} />
      <Route path="/dossiers" element={<DossiersView />} />
      <Route path="/clients" element={<ClientsView />} />
      <Route path="/services" element={<Services />} />

      {/* Who sees which tab is in lib/pages.ts; the layout checks it, also for a page opened by address. */}
      <Route path="/account" element={<SectionLayout section={account} />}>
        <Route path="profile" element={<ProfileView />} />
        <Route path="security" element={<SecurityView />} />
        <Route path="devices" element={<DevicesView />} />
        <Route path="data" element={<MyDataView />} />
        <Route path="accuracy" element={<AccuracyView />} />
      </Route>
      <Route path="/reports" element={<SectionLayout section={reports} />}>
        <Route path="firm-overview" element={<FirmOverviewView />} />
        <Route path="team-week" element={<TeamWeekView />} />
        <Route path="pilot" element={<PilotReportView />} />
        <Route path="export" element={<ExportView />} />
      </Route>
      <Route path="/settings" element={<SectionLayout section={firmSettings} />}>
        <Route path="general" element={<FirmSettingsView />} />
        <Route path="people" element={<PeopleView />} />
        <Route path="teams" element={<TeamsView />} />
        <Route path="devices" element={<FirmDevicesView />} />
        <Route path="services" element={<ServiceTypesView />} />
        <Route path="microsoft365" element={<FirmMicrosoft365Card />} />
        <Route path="audit" element={<AuditView />} />
      </Route>
      {Object.entries(moved).map(([from, to]) => (
        <Route key={from} path={from} element={<Moved to={to} />} />
      ))}
    </Route>

    <Route path="*" element={<Navigate to="/" replace />} />
  </Routes>
)

export default AppRoutes

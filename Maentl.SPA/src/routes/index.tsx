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
import SecurityView from "@/pages/SecurityView"
import StepUpDialog from "@/components/StepUpDialog"
import Microsoft365View, { Microsoft365ApprovedView } from "@/pages/Microsoft365View"
import MfaSetupView from "@/pages/MfaSetupView"
import Sidebar from "@/components/Sidebar"
import Header from "@/components/Header"
import { useAuth } from "@/context/AuthContext"
import { can, homePath, type Permission } from "@/lib/roles"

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

/** A page opened by address without the permission for it: says so, instead of a page full of errors. */
const Needs: React.FC<{ permission: Permission }> = ({ permission }) => {
  const { user } = useAuth()
  if (can(user, permission)) return <Outlet />
  return (
    <div>
      <h1 className="mb-2 text-2xl font-bold">No access</h1>
      <p className="text-muted-foreground">Your role does not include this page. Ask your firm's admin if you need it.</p>
    </div>
  )
}

const Home: React.FC = () => <Navigate to={homePath(useAuth().user)} replace />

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
        <Route path="/my-accuracy" element={<AccuracyView />} />
        <Route path="/devices" element={<DevicesView />} />
        <Route path="/microsoft365" element={<Microsoft365View />} />
      </Route>
      <Route element={<Needs permission="TimeApprove" />}>
        <Route path="/approvals" element={<ApprovalsView />} />
      </Route>
      <Route element={<Needs permission="TimeView" />}>
        <Route path="/team-week" element={<TeamWeekView />} />
      </Route>
      <Route element={<Needs permission="FirmTime" />}>
        <Route path="/firm-overview" element={<FirmOverviewView />} />
        <Route path="/pilot-report" element={<PilotReportView />} />
      </Route>
      <Route element={<Needs permission="TimeExport" />}>
        <Route path="/export" element={<ExportView />} />
      </Route>
      <Route path="/dossiers" element={<DossiersView />} />
      <Route path="/clients" element={<ClientsView />} />
      <Route path="/services" element={<ServiceTypesView />} />
      <Route element={<Needs permission="UsersManage" />}>
        <Route path="/people" element={<PeopleView />} />
        <Route path="/teams" element={<TeamsView />} />
      </Route>
      <Route element={<Needs permission="DevicesManage" />}>
        <Route path="/firm-devices" element={<FirmDevicesView />} />
      </Route>
      <Route element={<Needs permission="SettingsManage" />}>
        <Route path="/firm-settings" element={<FirmSettingsView />} />
      </Route>
      <Route element={<Needs permission="AuditView" />}>
        <Route path="/audit" element={<AuditView />} />
      </Route>
      <Route path="/my-data" element={<MyDataView />} />
      <Route path="/security" element={<SecurityView />} />
    </Route>

    <Route path="*" element={<Navigate to="/" replace />} />
  </Routes>
)

export default AppRoutes

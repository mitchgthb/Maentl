import type React from "react"
import { Routes, Route, Navigate, Outlet, useLocation } from "react-router"
import { Loader2 } from "lucide-react"
import InboxView from "@/pages/InboxView"
import TimeView from "@/pages/TimeView"
import DossiersView from "@/pages/DossiersView"
import ClientsView from "@/pages/ClientsView"
import ServiceTypesView from "@/pages/ServiceTypesView"
import ApprovalsView from "@/pages/ApprovalsView"
import DevicesView from "@/pages/DevicesView"
import LoginView from "@/pages/LoginView"
import MfaSetupView from "@/pages/MfaSetupView"
import Sidebar from "@/components/Sidebar"
import Header from "@/components/Header"
import { useAuth } from "@/context/AuthContext"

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
      <div className="flex-1 flex flex-col min-h-screen">
        <Header />
        <main className="flex-1 p-6">
          <Outlet />
        </main>
      </div>
    </div>
  )
}

const AppRoutes: React.FC = () => (
  <Routes>
    <Route path="/login" element={<LoginView />} />
    <Route path="/mfa-setup" element={<MfaSetupView />} />

    <Route element={<ProtectedLayout />}>
      <Route path="/" element={<Navigate to="/inbox" replace />} />
      <Route path="/inbox" element={<InboxView />} />
      <Route path="/time" element={<TimeView />} />
      <Route path="/dossiers" element={<DossiersView />} />
      <Route path="/clients" element={<ClientsView />} />
      <Route path="/services" element={<ServiceTypesView />} />
      <Route path="/approvals" element={<ApprovalsView />} />
      <Route path="/devices" element={<DevicesView />} />
    </Route>

    <Route path="*" element={<Navigate to="/inbox" replace />} />
  </Routes>
)

export default AppRoutes

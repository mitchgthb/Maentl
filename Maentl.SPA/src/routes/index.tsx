import type React from "react"
import { Routes, Route, Navigate, Outlet, useLocation } from "react-router"
import { Loader2 } from "lucide-react"
import DocumentsView from "@/pages/DocumentsView"
import CustomersView from "@/pages/CustomersView"
import ProjectsView from "@/pages/ProjectsView"
import WorksView from "@/pages/WorksView"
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
      <Route path="/" element={<Navigate to="/documents" replace />} />
      <Route path="/documents" element={<DocumentsView />} />
      <Route path="/customers" element={<CustomersView />} />
      <Route path="/projects" element={<ProjectsView />} />
      <Route path="/works" element={<WorksView />} />
    </Route>

    <Route path="*" element={<Navigate to="/documents" replace />} />
  </Routes>
)

export default AppRoutes

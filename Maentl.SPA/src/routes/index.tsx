import type React from "react"
import { Routes, Route, Navigate } from "react-router"
import DocumentsView from "@/pages/DocumentsView"
import CustomersView from "@/pages/CustomersView"
import ProjectsView from "@/pages/ProjectsView"
import WorksView from "@/pages/WorksView"
import LoginView from "@/pages/LoginView"

// Protected Route wrapper component.
// The redirect stays off until the BFF login exists (Phase 1 week 2); then enable:
//   const { isAuthenticated, loading } = useAuth()
//   if (!loading && !isAuthenticated) return <Navigate to="/login" replace />
// This is UX only: the API rejects every unauthenticated request regardless.
const AuthenticatedRoute: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  return <>{children}</>
}

const AppRoutes: React.FC = () => {
  return (
    <Routes>
      <Route path="/" element={<Navigate to="/documents" replace />} />

      <Route
        path="/documents"
        element={
          <AuthenticatedRoute>
            <DocumentsView />
          </AuthenticatedRoute>
        }
      />

      <Route
        path="/customers"
        element={
          <AuthenticatedRoute>
            <CustomersView />
          </AuthenticatedRoute>
        }
      />

      <Route
        path="/projects"
        element={
          <AuthenticatedRoute>
            <ProjectsView />
          </AuthenticatedRoute>
        }
      />

      <Route
        path="/works"
        element={
          <AuthenticatedRoute>
            <WorksView />
          </AuthenticatedRoute>
        }
      />

      <Route path="/login" element={<LoginView />} />
    </Routes>
  )
}

export default AppRoutes

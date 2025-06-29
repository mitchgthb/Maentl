import type React from "react"
import { Routes, Route, Navigate } from "react-router-dom"
import { useIsAuthenticated } from "@azure/msal-react"
import DocumentsView from "@/pages/DocumentsView"
import CustomersView from "@/pages/CustomersView"
import ProjectsView from "@/pages/ProjectsView"
import WorkEntriesView from "@/pages/WorkEntriesView"
import LoginView from "@/pages/LoginView"
import EmailActivityLog from "../pages/EmailActivityLog"

// Protected Route wrapper component
const AuthenticatedRoute: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const isAuthenticated = useIsAuthenticated()

  if (!isAuthenticated) {
    return <Navigate to="/login" replace />
  }

  return <>{children}</>
}

import DashboardLayout from "../components/DashboardLayout";

const AppRoutes: React.FC = () => {
  return (
    <Routes>
      <Route path="/login" element={<LoginView />} />
      <Route element={<AuthenticatedRoute><DashboardLayout /></AuthenticatedRoute>}>
        <Route path="/" element={<Navigate to="/documents" replace />} />
        <Route path="/documents" element={<DocumentsView />} />
        <Route path="/customers" element={<CustomersView />} />
        <Route path="/projects" element={<ProjectsView />} />
        <Route path="/workentries" element={<WorkEntriesView />} />
        <Route path="/email-activity" element={<EmailActivityLog />} />
      </Route>
    </Routes>
  );
}


export default AppRoutes

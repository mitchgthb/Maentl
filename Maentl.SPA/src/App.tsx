import type React from "react"
import { BrowserRouter } from "react-router-dom"
import { AuthProvider } from "./context/AuthContext"
import AppRoutes from "./routes"
import Sidebar from "./components/Sidebar"
import Header from "./components/Header"
import EmailSyncManager from "./components/EmailSyncManager"

const App: React.FC = () => {
  return (
    <AuthProvider>
      {/* EmailSyncManager automatically fetches emails after login */}
      <EmailSyncManager />
      
      <BrowserRouter>
        <AppRoutes />
      </BrowserRouter>
    </AuthProvider>
  )
}

export default App

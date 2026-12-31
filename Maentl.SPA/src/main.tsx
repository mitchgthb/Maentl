import "./lib/strictZod"
import React from "react"
import ReactDOM from "react-dom/client"
import App from "./App"
import { language } from "./lib/i18n"
import "./index.css"

document.documentElement.lang = language // for screen readers and hyphenation

const root = ReactDOM.createRoot(document.getElementById("root") as HTMLElement)

root.render(
  <React.StrictMode>
    <App />
  </React.StrictMode>,
)

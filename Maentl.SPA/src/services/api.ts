// src/services/api.ts
// Temporary hand-written client; replaced by the Orval-generated client in Phase 1 week 3.

import type { Document, Customer, Project, Work } from "../utils/types"

// Same origin: the dev server (and later the production host) serves /api.
const API_BASE_URL = "/api"

async function apiRequest<T>(path: string): Promise<T> {
  // The session cookie set by the BFF is sent automatically; no tokens in the browser.
  const res = await fetch(`${API_BASE_URL}${path}`, {
    credentials: "same-origin",
    headers: { "Content-Type": "application/json", "X-CSRF": "1" },
  })
  if (!res.ok) {
    throw new Error(`API error ${res.status}: ${res.statusText}`)
  }
  return res.json() as Promise<T>
}

export const getDocuments = (): Promise<Document[]> =>
  apiRequest<Document[]>("/documents")

export const getCustomers = (): Promise<Customer[]> =>
  apiRequest<Customer[]>("/customers")

export const getProjects = (): Promise<Project[]> =>
  apiRequest<Project[]>("/projects")

export const getWorks = (): Promise<Work[]> =>
  apiRequest<Work[]>("/workentries")

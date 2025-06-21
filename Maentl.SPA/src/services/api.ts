import type { Document, Customer, Project, Work } from "../utils/types";
import type { EmailActivityDto } from "../types/email";
import { getAccessToken } from "./authService";

const API_BASE_URL = import.meta.env.VITE_API_BASE_URL ?? "http://localhost:5145/api";

// Inject MSAL token into every request
async function createAuthHeaders(): Promise<HeadersInit> {
  const token = await getAccessToken();
  console.log(token)
  return {
    "Content-Type": "application/json",
    ...(token ? { Authorization: `Bearer ${token}` } : {}),
  };
}

// Generic GET request wrapper
async function apiRequest<T>(path: string): Promise<T> {
  const headers = await createAuthHeaders();
  const res = await fetch(`${API_BASE_URL}${path}`, { headers });

  if (!res.ok) {
    const errText = await res.text();
    console.error(`GET ${path} failed:`, errText);
    throw new Error(`API error ${res.status}: ${res.statusText}`);
  }

  return res.json() as Promise<T>;
}

// 🔁 Generic POST request wrapper
async function apiPost<T>(path: string, data?: object): Promise<T> {
  const headers = await createAuthHeaders();
  const res = await fetch(`${API_BASE_URL}${path}`, {
    method: "POST",
    headers,
    body: JSON.stringify(data ?? {}),
  });

  if (!res.ok) {
    const errText = await res.text();
    console.error(`POST ${path} failed:`, errText);
    throw new Error(`API error ${res.status}: ${res.statusText}`);
  }

  return res.json() as Promise<T>;
}

// 🗂️ Standard endpoints
export const getDocuments = (): Promise<Document[]> =>
  apiRequest<Document[]>("/documents");

export const getCustomers = (): Promise<Customer[]> =>
  apiRequest<Customer[]>("/customers");

export const getProjects = (): Promise<Project[]> =>
  apiRequest<Project[]>("/projects");

export const getWorks = (): Promise<Work[]> =>
  apiRequest<Work[]>("/workentries");

// 📩 Fetched + processed Outlook emails as work entries
export const getEmailActivities = (): Promise<EmailActivityDto[]> =>
  apiPost<EmailActivityDto[]>("/emailactivity/fetch");

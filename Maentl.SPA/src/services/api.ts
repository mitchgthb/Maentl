import type { Document, Customer, Project, WorkEntry } from "../utils/types";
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

export const getWorkEntries = (): Promise<WorkEntry[]> =>
  apiRequest<WorkEntry[]>("/workentries");

// 📩 Fetch emails from Graph API and process them to create WorkEntries
export const fetchAndProcessEmails = async (): Promise<{totalEmails: number, processedItems: any[]}> => {
  return apiPost<{totalEmails: number, processedItems: any[]}>(`/emailactivity/fetch`);
};

// 📩 Get saved email activities for the logged-in user
// If fetchFirst is true, it will first fetch new emails from Graph API
export const getEmailActivities = async (fetchFirst = false): Promise<EmailActivityDto[]> => {
  const userEmail = localStorage.getItem("userEmail");
  if (!userEmail) throw new Error("No user email in localStorage");
  
  // Optionally fetch emails from Graph API before getting activities
  if (fetchFirst) {
    try {
      const fetchResult = await fetchAndProcessEmails();
      console.log(`Fetched ${fetchResult.totalEmails} emails, processed ${fetchResult.processedItems.length} items`);
    } catch (error) {
      console.error("Error fetching emails from Graph:", error);
      // Continue with loading existing activities even if fetch fails
    }
  }
  
  // Get existing email activities
  return apiRequest<EmailActivityDto[]>(`/emailactivity/user/${encodeURIComponent(userEmail)}`);
};

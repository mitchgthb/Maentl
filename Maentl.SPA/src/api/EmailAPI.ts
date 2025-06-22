import { API_BASE_URL } from "../services/api";

export interface EmailSendRequest {
  to: string;
  subject: string;
  body: string;
  projectId?: string;
}

export interface EmailSendResponse {
  message: string;
  emailId: string;
  workEntryId: string;
  effortHours: number;
  workType: string;
  complexityScore: number;
}

export async function sendEmail(data: EmailSendRequest): Promise<EmailSendResponse> {
  const res = await fetch(`${API_BASE_URL}/email/send`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(data),
  });
  if (!res.ok) {
    throw new Error(`API error: ${res.status}`);
  }
  return res.json();
}

export interface EmailAttachmentDto {
  fileName: string;
  contentType: string;
  contentBytes: string;
}

export interface EmailActivityDto {
  messageId: string;
  sender: string;
  recipient: string;
  subject: string;
  body: string;
  sentAt: string;
  userEmail: string;
  projectId?: number;
  attachments: EmailAttachmentDto[];
}

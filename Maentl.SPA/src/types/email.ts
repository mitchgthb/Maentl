export interface EmailAttachmentDto {
  fileName: string;
  contentType?: string;
  contentBytes?: string;
  previewUrl?: string;
} // previewUrl is optional, only present if file is on SharePoint or similar

import { WorkTypeEnum } from "./enums";

export interface EmailActivityDto {
  messageId: string;
  sender: string;
  recipient: string;
  subject: string;
  body: string;
  sentAt: string;
  userEmail?: string;
  projectId?: number;
  estimatedEffortMinutes?: number;
  parsingStrategy?: string;
  tags?: string;
  workEntryId?: number;
  isBillable?: boolean;
  workType?: WorkTypeEnum | string;
  attachments: EmailAttachmentDto[];
}
